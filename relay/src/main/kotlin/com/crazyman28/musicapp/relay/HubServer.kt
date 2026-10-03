package com.crazyman28.musicapp.relay

import com.crazyman28.musicapp.sync.protocol.ApiError
import com.crazyman28.musicapp.sync.protocol.BlobNames
import com.crazyman28.musicapp.sync.protocol.ChangesResponse
import com.crazyman28.musicapp.sync.protocol.HubIdentity
import com.crazyman28.musicapp.sync.protocol.HubInfo
import com.crazyman28.musicapp.sync.protocol.PairRequest
import com.crazyman28.musicapp.sync.protocol.Protocol
import com.crazyman28.musicapp.sync.protocol.PushRequest
import com.crazyman28.musicapp.sync.protocol.PushResponse
import com.crazyman28.musicapp.sync.protocol.PushStatus
import com.crazyman28.musicapp.sync.protocol.RecordTypes
import com.crazyman28.musicapp.sync.protocol.SongAudio
import com.crazyman28.musicapp.sync.protocol.SyncJson
import com.crazyman28.musicapp.sync.protocol.SyncRecord
import io.ktor.http.ContentType
import io.ktor.http.HttpHeaders
import io.ktor.http.HttpStatusCode
import io.ktor.server.application.Application
import io.ktor.server.application.ApplicationCall
import io.ktor.server.application.install
import io.ktor.server.engine.EmbeddedServer
import io.ktor.server.engine.embeddedServer
import io.ktor.server.engine.sslConnector
import io.ktor.server.http.content.LocalFileContent
import io.ktor.server.netty.Netty
import io.ktor.server.netty.NettyApplicationEngine
import io.ktor.server.plugins.autohead.AutoHeadResponse
import io.ktor.server.plugins.origin
import io.ktor.server.plugins.partialcontent.PartialContent
import io.ktor.server.plugins.statuspages.StatusPages
import io.ktor.server.request.contentLength
import io.ktor.server.request.header
import io.ktor.server.request.receiveChannel
import io.ktor.server.response.header
import io.ktor.server.response.respond
import io.ktor.server.response.respondText
import io.ktor.server.routing.delete
import io.ktor.server.routing.get
import io.ktor.server.routing.post
import io.ktor.server.routing.put
import io.ktor.server.routing.routing
import io.ktor.utils.io.ByteReadChannel
import io.ktor.utils.io.readAvailable
import java.io.ByteArrayOutputStream
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.runBlocking
import kotlinx.coroutines.withContext
import kotlinx.serialization.encodeToString
import org.slf4j.LoggerFactory

/**
 * The hub's HTTPS API. There is deliberately no plaintext listener: the only connector is TLS with
 * the hub's pinned certificate. Everything except `/v1/info` and `/v1/pair` needs a device token in
 * the Authorization header; tokens are never accepted in a URL, and nothing here logs headers or
 * bodies.
 */
class HubServer(
    private val store: HubStore,
    private val blobs: BlobStore,
    private val identity: HubIdentity,
    private val kind: String,
    private val name: () -> String,
    private val port: Int,
    private val bindHost: String = "0.0.0.0",
    private val now: () -> Long = System::currentTimeMillis,
    private val pairingLimiter: FailureRateLimiter = FailureRateLimiter(now = now),
) {
    private val log = LoggerFactory.getLogger(HubServer::class.java)
    private var server: EmbeddedServer<NettyApplicationEngine, NettyApplicationEngine.Configuration>? = null

    /** The port actually bound (differs from the requested one when that was 0). */
    val boundPort: Int
        get() = checkNotNull(server) { "The hub is not running" }.let { running ->
            runBlocking { running.engine.resolvedConnectors() }.first().port
        }

    @Synchronized
    fun start() {
        check(server == null) { "The hub is already running" }
        val created = embeddedServer(
            Netty,
            rootConfig = io.ktor.server.application.serverConfig { module { hubModule() } },
        ) {
            // HTTP/1.1 only: large uploads and range reads stay simple and predictable.
            enableHttp2 = false
            sslConnector(
                keyStore = identity.keyStore,
                keyAlias = HubIdentity.ALIAS,
                keyStorePassword = { identity.keyStorePassword },
                privateKeyPassword = { identity.keyStorePassword },
            ) {
                host = bindHost
                port = this@HubServer.port
                enabledProtocols = listOf("TLSv1.3", "TLSv1.2")
            }
        }
        created.start(wait = false)
        server = created
        log.info("Hub '{}' listening on {}:{}", name(), bindHost, boundPort)
    }

    @Synchronized
    fun stop() {
        server?.stop(gracePeriodMillis = 500, timeoutMillis = 2_000)
        server = null
    }

    private fun Application.hubModule() {
        install(PartialContent)
        install(AutoHeadResponse)
        install(StatusPages) {
            exception<InvalidRecordException> { call, e -> call.respondError(HttpStatusCode.BadRequest, "invalid_record", e.message ?: "Invalid record") }
            exception<BadRequest> { call, e -> call.respondError(e.status, e.code, e.message ?: "Bad request") }
            // Never leak internals to a client; the details stay in the server log.
            exception<Throwable> { call, e ->
                log.error("Unhandled error serving {} {}", call.request.local.method.value, call.request.local.uri, e)
                call.respondError(HttpStatusCode.InternalServerError, "internal_error", "Something went wrong on the hub")
            }
        }

        routing {
            get("/v1/info") {
                call.respondJson(HubInfo(store.hubId, kind, name(), Protocol.VERSION, now()))
            }

            post("/v1/pair") {
                val client = call.request.origin.remoteAddress
                if (pairingLimiter.isLimited(client)) {
                    call.response.header(HttpHeaders.RetryAfter, pairingLimiter.retryAfterSeconds(client).toString())
                    return@post call.respondError(HttpStatusCode.TooManyRequests, "rate_limited", "Too many failed attempts. Try again later.")
                }
                val request = call.receiveJson<PairRequest>(MAX_SMALL_BODY)
                val paired = withContext(Dispatchers.IO) { store.redeemPairingToken(request.token, request.deviceName, request.platform) }
                if (paired == null) {
                    pairingLimiter.recordFailure(client)
                    // Unknown, used and expired codes look identical on purpose.
                    return@post call.respondError(HttpStatusCode.Unauthorized, "invalid_code", "That pairing code is not valid. Generate a new one on the host.")
                }
                call.respondJson(paired)
            }

            get("/v1/changes") {
                call.requireDevice() ?: return@get
                val since = call.request.queryParameters["since"]?.toLongOrNull()?.coerceAtLeast(0) ?: 0L
                val limit = call.request.queryParameters["limit"]?.toIntOrNull() ?: Protocol.MAX_RECORDS_PER_PULL
                call.respondJson<ChangesResponse>(withContext(Dispatchers.IO) { store.changesSince(since, limit) })
            }

            post("/v1/changes") {
                val device = call.requireDevice() ?: return@post
                val request = call.receiveJson<PushRequest>(Protocol.MAX_CHANGES_BODY_BYTES)
                val response = withContext(Dispatchers.IO) { applyPush(device, request.records) }
                call.respondJson(response)
            }

            get("/v1/blobs/{name}") {
                call.requireDevice() ?: return@get
                val blobName = call.parameters["name"].orEmpty()
                val (file, sha) = withContext(Dispatchers.IO) {
                    blobs.fileFor(blobName)?.takeIf { it.isFile }?.let { it to blobs.sha256(blobName) }
                } ?: return@get call.respondError(HttpStatusCode.NotFound, "not_found", "No such file")
                call.response.header(HttpHeaders.ETag, "\"$sha\"")
                call.response.header(SHA_HEADER, sha.orEmpty())
                call.respond(LocalFileContent(file, contentTypeFor(blobName)))
            }

            put("/v1/blobs/{name}") {
                call.requireDevice() ?: return@put
                val blobName = call.parameters["name"].orEmpty()
                val upload = blobs.beginUpload(blobName)
                    ?: return@put call.respondError(HttpStatusCode.BadRequest, "invalid_name", "Not a valid file name")
                upload.use {
                    val sha = call.request.header(SHA_HEADER)?.trim()
                    if (sha == null || !BlobNames.isValidSha256(sha.lowercase())) {
                        return@put call.respondError(HttpStatusCode.BadRequest, "missing_hash", "$SHA_HEADER must be the file's SHA-256 in hex")
                    }
                    val declared = call.request.contentLength()
                        ?: return@put call.respondError(HttpStatusCode.LengthRequired, "length_required", "Content-Length is required")
                    if (declared > Protocol.MAX_BLOB_BYTES) {
                        return@put call.respondError(HttpStatusCode.PayloadTooLarge, "too_large", "That file is larger than this hub accepts")
                    }
                    val channel = call.receiveChannel()
                    val buffer = ByteArray(COPY_BUFFER)
                    while (true) {
                        val read = channel.readAvailable(buffer, 0, buffer.size)
                        if (read < 0) break
                        val accepted = withContext(Dispatchers.IO) { upload.write(buffer, 0, read) }
                        if (!accepted) return@put call.respondError(HttpStatusCode.PayloadTooLarge, "too_large", "That file is larger than this hub accepts")
                    }
                    val result = withContext(Dispatchers.IO) { upload.commit(sha, declared) }
                    when (result) {
                        PutResult.Stored -> call.respond(HttpStatusCode.NoContent)
                        PutResult.HashMismatch -> call.respondError(HttpStatusCode.UnprocessableEntity, "hash_mismatch", "The upload does not match its SHA-256")
                        PutResult.Incomplete -> call.respondError(HttpStatusCode.BadRequest, "incomplete", "The upload ended before Content-Length bytes arrived")
                        PutResult.TooLarge -> call.respondError(HttpStatusCode.PayloadTooLarge, "too_large", "More data arrived than Content-Length announced")
                    }
                }
            }

            delete("/v1/devices/me") {
                val device = call.requireDevice() ?: return@delete
                withContext(Dispatchers.IO) { store.revokeDevice(device.id) }
                call.respond(HttpStatusCode.NoContent)
            }
        }
    }

    /** Applies a push and works out which audio files the hub still lacks. */
    private fun applyPush(device: DeviceInfo, records: List<SyncRecord>): PushResponse {
        val results = store.push(device.id, records)
        val needBlobs = LinkedHashSet<String>()
        records.zip(results).forEach { (record, result) ->
            if (record.type != RecordTypes.SONG || result.status != PushStatus.ACCEPTED) return@forEach
            if (record.deleted) {
                // The song is gone everywhere; reclaim its audio.
                blobNamesForKey(record.key).forEach(blobs::delete)
                return@forEach
            }
            val audio = runCatching { SyncJson.decodeFromJsonElement(SongAudio.serializer(), record.fields["audio"] ?: return@forEach) }.getOrNull()
                ?: return@forEach
            val blobName = runCatching { BlobNames.of(record.key, audio.ext) }.getOrNull() ?: return@forEach
            if (blobs.sha256(blobName) != audio.sha256.lowercase()) needBlobs.add(blobName)
        }
        return PushResponse(results, needBlobs.toList())
    }

    /** Every stored file for a song key, whatever its extension (a song re-downloaded in another format). */
    private fun blobNamesForKey(videoId: String): List<String> =
        blobs.directory.list { _, n -> BlobNames.parse(n)?.first == videoId }?.toList().orEmpty()

    // ---- plumbing ------------------------------------------------------------------------------------------

    private class BadRequest(val status: HttpStatusCode, val code: String, message: String) : RuntimeException(message)

    /** The authenticated device, or null after answering 401. */
    private suspend fun ApplicationCall.requireDevice(): DeviceInfo? {
        val header = request.header(HttpHeaders.Authorization)
        val token = header?.takeIf { it.startsWith("Bearer ", ignoreCase = true) }?.substring(7)?.trim()
        val device = token?.takeIf { it.isNotEmpty() }?.let { withContext(Dispatchers.IO) { store.authenticate(it) } }
        if (device == null) {
            response.header(HttpHeaders.WWWAuthenticate, "Bearer")
            respondError(HttpStatusCode.Unauthorized, "unauthorized", "This device is not paired with the hub, or was removed from it")
        }
        return device
    }

    private suspend inline fun <reified T> ApplicationCall.receiveJson(limit: Long): T {
        val text = receiveBoundedText(limit)
        return try {
            SyncJson.decodeFromString<T>(text)
        } catch (e: kotlinx.serialization.SerializationException) {
            throw BadRequest(HttpStatusCode.BadRequest, "invalid_json", "The request body is not valid")
        } catch (e: IllegalArgumentException) {
            throw BadRequest(HttpStatusCode.BadRequest, "invalid_json", "The request body is not valid")
        }
    }

    /** Reads a body of at most [limit] bytes; anything longer is refused without being buffered. */
    private suspend fun ApplicationCall.receiveBoundedText(limit: Long): String {
        if ((request.contentLength() ?: 0L) > limit) throw BadRequest(HttpStatusCode.PayloadTooLarge, "too_large", "The request is too large")
        val channel: ByteReadChannel = receiveChannel()
        val out = ByteArrayOutputStream()
        val buffer = ByteArray(8 * 1024)
        while (true) {
            val read = channel.readAvailable(buffer, 0, buffer.size)
            if (read < 0) break
            if (out.size() + read > limit) throw BadRequest(HttpStatusCode.PayloadTooLarge, "too_large", "The request is too large")
            out.write(buffer, 0, read)
        }
        return out.toString(Charsets.UTF_8)
    }

    private suspend inline fun <reified T> ApplicationCall.respondJson(value: T, status: HttpStatusCode = HttpStatusCode.OK) {
        respondText(SyncJson.encodeToString(value), ContentType.Application.Json, status)
    }

    private suspend fun ApplicationCall.respondError(status: HttpStatusCode, code: String, message: String) {
        respondJson(ApiError(code, message), status)
    }

    private fun contentTypeFor(name: String): ContentType = when (name.substringAfterLast('.')) {
        "m4a", "mp4" -> ContentType("audio", "mp4")
        "webm" -> ContentType("audio", "webm")
        "opus", "ogg" -> ContentType("audio", "ogg")
        "mp3" -> ContentType("audio", "mpeg")
        "aac" -> ContentType("audio", "aac")
        "flac" -> ContentType("audio", "flac")
        "wav" -> ContentType("audio", "wav")
        else -> ContentType.Application.OctetStream
    }

    private companion object {
        const val SHA_HEADER = "X-Content-SHA256"
        const val MAX_SMALL_BODY = 16L * 1024
        const val COPY_BUFFER = 64 * 1024
    }
}
