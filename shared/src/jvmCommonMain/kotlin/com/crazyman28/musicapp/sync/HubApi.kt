package com.crazyman28.musicapp.sync

import com.crazyman28.musicapp.sync.protocol.ApiError
import com.crazyman28.musicapp.sync.protocol.ChangesResponse
import com.crazyman28.musicapp.sync.protocol.HubInfo
import com.crazyman28.musicapp.sync.protocol.PairRequest
import com.crazyman28.musicapp.sync.protocol.PairResponse
import com.crazyman28.musicapp.sync.protocol.PinnedTls
import com.crazyman28.musicapp.sync.protocol.PushRequest
import com.crazyman28.musicapp.sync.protocol.PushResponse
import com.crazyman28.musicapp.sync.protocol.SyncJson
import com.crazyman28.musicapp.sync.protocol.SyncRecord
import java.io.File
import java.io.IOException
import java.io.RandomAccessFile
import java.security.MessageDigest
import java.security.SecureRandom
import java.util.concurrent.TimeUnit
import javax.net.ssl.SSLContext
import kotlin.coroutines.resume
import kotlin.coroutines.resumeWithException
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.currentCoroutineContext
import kotlinx.coroutines.ensureActive
import kotlinx.coroutines.suspendCancellableCoroutine
import kotlinx.coroutines.withContext
import kotlinx.serialization.encodeToString
import okhttp3.Call
import okhttp3.Callback
import okhttp3.MediaType.Companion.toMediaType
import okhttp3.OkHttpClient
import okhttp3.Request
import okhttp3.RequestBody
import okhttp3.RequestBody.Companion.asRequestBody
import okhttp3.RequestBody.Companion.toRequestBody
import okhttp3.Response

/** The hub answered, but not with success. [status] is the HTTP status; 401 means this device is not (or no longer) paired. */
class HubApiException(val status: Int, val code: String?, message: String) : IOException(message) {
    val isUnauthorized: Boolean get() = status == 401
}

/**
 * Talks to one hub address over HTTPS, trusting exactly the certificate the device was paired with.
 *
 * This deliberately does not use the app's shared HTTP client: that one logs request URLs, and this
 * client carries a credential. It has no logging at all, and the token only ever travels in the
 * Authorization header.
 */
class HubApi(
    val baseUrl: String,
    fingerprint: String,
    private val deviceToken: String? = null,
    connectTimeoutSeconds: Long = 10,
    readTimeoutSeconds: Long = 60,
) {
    internal val http: OkHttpClient = run {
        val trust = PinnedTls.trustManager(fingerprint)
        val context = SSLContext.getInstance("TLS").apply { init(null, arrayOf(trust), SecureRandom()) }
        OkHttpClient.Builder()
            .sslSocketFactory(context.socketFactory, trust)
            .hostnameVerifier(PinnedTls.hostnameVerifier)
            .connectTimeout(connectTimeoutSeconds, TimeUnit.SECONDS)
            .readTimeout(readTimeoutSeconds, TimeUnit.SECONDS)
            .writeTimeout(readTimeoutSeconds, TimeUnit.SECONDS)
            // The engine decides when to retry; a silent retry of a half-sent upload is not wanted.
            .retryOnConnectionFailure(false)
            .build()
    }

    suspend fun info(): HubInfo = get("/v1/info", authenticated = false).decode()

    suspend fun pair(token: String, deviceName: String, platform: String): PairResponse =
        postJson("/v1/pair", SyncJson.encodeToString(PairRequest(token, deviceName, platform)), authenticated = false).decode()

    suspend fun changes(since: Long, limit: Int = 500): ChangesResponse = get("/v1/changes?since=$since&limit=$limit").decode()

    suspend fun push(records: List<SyncRecord>): PushResponse =
        postJson("/v1/changes", SyncJson.encodeToString(PushRequest(records))).decode()

    /** The hub's SHA-256 of a stored file, or null when it has no such file. */
    suspend fun blobHash(name: String): String? {
        val request = request("/v1/blobs/$name").head().build()
        http.newCall(request).await().use { response ->
            return when {
                response.code == 404 -> null
                response.isSuccessful -> response.header(SHA_HEADER)
                else -> throw response.toException()
            }
        }
    }

    suspend fun uploadBlob(name: String, file: File, sha256: String) {
        val body = file.asRequestBody("application/octet-stream".toMediaType())
        val request = request("/v1/blobs/$name").header(SHA_HEADER, sha256).put(body).build()
        http.newCall(request).await().use { response ->
            if (!response.isSuccessful) throw response.toException()
        }
    }

    /**
     * Downloads [name] into [partFile] and returns it once complete and verified, resuming from what
     * an earlier attempt already wrote. The file is checked against [expectedSha256] before it is
     * returned; a mismatch deletes the partial file so the next attempt starts clean.
     */
    suspend fun downloadBlob(name: String, partFile: File, expectedSha256: String, onProgress: (Long) -> Unit = {}): File {
        var resumeFrom = if (partFile.isFile) partFile.length() else 0L
        val request = request("/v1/blobs/$name").also { if (resumeFrom > 0) it.header("Range", "bytes=$resumeFrom-") }.get().build()
        http.newCall(request).await().use { response ->
            when {
                response.code == 416 -> { // our partial file is not a prefix of anything; start over
                    partFile.delete()
                    throw IOException("Resume failed; will retry from the start")
                }
                !response.isSuccessful -> throw response.toException()
            }
            // The hub ignored the Range header and sent everything: overwrite instead of appending.
            if (response.code == 200) resumeFrom = 0
            val body = response.body
            withContext(Dispatchers.IO) {
                RandomAccessFile(partFile, "rw").use { out ->
                    if (resumeFrom == 0L) out.setLength(0)
                    out.seek(resumeFrom)
                    val buffer = ByteArray(COPY_BUFFER)
                    val source = body.source()
                    while (true) {
                        currentCoroutineContext().ensureActive()
                        val read = source.read(buffer)
                        if (read < 0) break
                        out.write(buffer, 0, read)
                        onProgress(out.filePointer)
                    }
                }
            }
        }
        val actual = withContext(Dispatchers.IO) { sha256Of(partFile) }
        if (!actual.equals(expectedSha256, ignoreCase = true)) {
            partFile.delete()
            throw IOException("The downloaded file for $name is corrupt (hash mismatch)")
        }
        return partFile
    }

    suspend fun removeThisDevice() {
        val request = request("/v1/devices/me").delete().build()
        http.newCall(request).await().use { response ->
            if (!response.isSuccessful && response.code != 401) throw response.toException()
        }
    }

    // ---- plumbing ---------------------------------------------------------------------------------------

    private fun request(path: String, authenticated: Boolean = true): Request.Builder {
        val builder = Request.Builder().url(baseUrl + path)
        if (authenticated) {
            builder.header("Authorization", "Bearer ${checkNotNull(deviceToken) { "This call needs a paired device" }}")
        }
        return builder
    }

    private suspend fun get(path: String, authenticated: Boolean = true): Response =
        http.newCall(request(path, authenticated).get().build()).await().also { if (!it.isSuccessful) throw it.toExceptionAndClose() }

    private suspend fun postJson(path: String, json: String, authenticated: Boolean = true): Response {
        val body: RequestBody = json.toRequestBody("application/json".toMediaType())
        return http.newCall(request(path, authenticated).post(body).build()).await().also { if (!it.isSuccessful) throw it.toExceptionAndClose() }
    }

    private inline fun <reified T> Response.decode(): T = use { SyncJson.decodeFromString<T>(body.string()) }

    private fun Response.toExceptionAndClose(): HubApiException = use { toException() }

    private fun Response.toException(): HubApiException {
        val text = runCatching { body.string() }.getOrDefault("")
        val error = runCatching { SyncJson.decodeFromString<ApiError>(text) }.getOrNull()
        return HubApiException(code, error?.error, error?.message ?: "The hub answered HTTP $code")
    }

    companion object {
        const val SHA_HEADER = "X-Content-SHA256"
        private const val COPY_BUFFER = 64 * 1024

        fun sha256Of(file: File): String {
            val digest = MessageDigest.getInstance("SHA-256")
            file.inputStream().use { input ->
                val buffer = ByteArray(COPY_BUFFER)
                while (true) {
                    val read = input.read(buffer)
                    if (read < 0) break
                    digest.update(buffer, 0, read)
                }
            }
            return digest.digest().joinToString("") { "%02x".format(it) }
        }
    }
}

/** Suspends until the response headers arrive; cancelling the coroutine cancels the call. */
private suspend fun Call.await(): Response = suspendCancellableCoroutine { continuation ->
    continuation.invokeOnCancellation { runCatching { cancel() } }
    enqueue(
        object : Callback {
            override fun onFailure(call: Call, e: IOException) {
                if (!continuation.isCancelled) continuation.resumeWithException(e)
            }

            override fun onResponse(call: Call, response: Response) {
                continuation.resume(response) { _, _, _ -> response.close() }
            }
        },
    )
}
