package com.crazyman28.musicapp.relay

import com.crazyman28.musicapp.sync.protocol.ApiError
import com.crazyman28.musicapp.sync.protocol.ChangesResponse
import com.crazyman28.musicapp.sync.protocol.HubIdentity
import com.crazyman28.musicapp.sync.protocol.HubInfo
import com.crazyman28.musicapp.sync.protocol.HubKind
import com.crazyman28.musicapp.sync.protocol.PairRequest
import com.crazyman28.musicapp.sync.protocol.PairResponse
import com.crazyman28.musicapp.sync.protocol.PairingLink
import com.crazyman28.musicapp.sync.protocol.PinnedTls
import com.crazyman28.musicapp.sync.protocol.Protocol
import com.crazyman28.musicapp.sync.protocol.PushRequest
import com.crazyman28.musicapp.sync.protocol.PushResponse
import com.crazyman28.musicapp.sync.protocol.PushStatus
import com.crazyman28.musicapp.sync.protocol.RecordTypes
import com.crazyman28.musicapp.sync.protocol.SongAudio
import com.crazyman28.musicapp.sync.protocol.SyncJson
import com.crazyman28.musicapp.sync.protocol.SyncRecord
import java.io.ByteArrayInputStream
import java.io.File
import java.io.IOException
import java.net.ProxySelector
import java.net.URI
import java.net.http.HttpClient
import java.net.http.HttpRequest
import java.net.http.HttpResponse
import java.nio.file.Files
import java.time.Duration
import kotlinx.serialization.encodeToString
import kotlinx.serialization.json.buildJsonObject
import kotlinx.serialization.json.put
import kotlin.test.Test
import kotlin.test.assertContentEquals
import kotlin.test.assertEquals
import kotlin.test.assertFailsWith
import kotlin.test.assertFalse
import kotlin.test.assertNotEquals
import kotlin.test.assertTrue

/** A real hub on a loopback port with real TLS, and a client that pins its certificate like the app does. */
internal class ServerFixture : AutoCloseable {
    val directory: File = Files.createTempDirectory("hub-server").toFile()
    val host = HubHost(
        HubConfig(
            dataDir = directory,
            name = "Test hub",
            kind = HubKind.PC,
            port = 0,
            bindHost = "127.0.0.1",
        ),
    ).also { it.start() }

    val base: String get() = "https://127.0.0.1:${host.port}"

    /** Trusts exactly this hub's certificate, nothing else. */
    val client: HttpClient = clientPinnedTo(host.fingerprint)

    fun clientPinnedTo(fingerprint: String): HttpClient = HttpClient.newBuilder()
        .sslContext(PinnedTls.sslContext(fingerprint))
        .proxy(ProxySelector.of(null))
        .connectTimeout(Duration.ofSeconds(10))
        .build()

    /** Pairs a new device the way a phone would: from a pairing link. */
    fun pair(deviceName: String = "Test phone"): PairResponse {
        val link: PairingLink = host.createPairingLink()
        val response = post("/v1/pair", SyncJson.encodeToString(PairRequest(link.token, deviceName, "test")))
        check(response.statusCode() == 200) { "pairing failed: ${response.statusCode()} ${response.body().decodeToString()}" }
        return SyncJson.decodeFromString(response.body().decodeToString())
    }

    fun send(request: HttpRequest.Builder, token: String? = null): HttpResponse<ByteArray> {
        token?.let { request.header("Authorization", "Bearer $it") }
        return client.send(request.timeout(Duration.ofSeconds(30)).build(), HttpResponse.BodyHandlers.ofByteArray())
    }

    fun get(path: String, token: String? = null, headers: Map<String, String> = emptyMap()): HttpResponse<ByteArray> =
        send(HttpRequest.newBuilder(URI.create(base + path)).GET().also { b -> headers.forEach { (k, v) -> b.header(k, v) } }, token)

    fun head(path: String, token: String? = null): HttpResponse<ByteArray> =
        send(HttpRequest.newBuilder(URI.create(base + path)).method("HEAD", HttpRequest.BodyPublishers.noBody()), token)

    fun post(path: String, json: String, token: String? = null): HttpResponse<ByteArray> =
        send(HttpRequest.newBuilder(URI.create(base + path)).header("Content-Type", "application/json").POST(HttpRequest.BodyPublishers.ofString(json)), token)

    fun put(path: String, bytes: ByteArray, sha: String? = sha256(bytes), token: String? = null): HttpResponse<ByteArray> =
        send(
            HttpRequest.newBuilder(URI.create(base + path)).PUT(HttpRequest.BodyPublishers.ofByteArray(bytes)).also { b ->
                sha?.let { b.header("X-Content-SHA256", it) }
            },
            token,
        )

    fun delete(path: String, token: String? = null): HttpResponse<ByteArray> =
        send(HttpRequest.newBuilder(URI.create(base + path)).DELETE(), token)

    fun push(token: String, vararg records: SyncRecord): PushResponse {
        val response = post("/v1/changes", SyncJson.encodeToString(PushRequest(records.toList())), token)
        check(response.statusCode() == 200) { "push failed: ${response.statusCode()} ${response.body().decodeToString()}" }
        return SyncJson.decodeFromString(response.body().decodeToString())
    }

    fun pull(token: String, since: Long = 0): ChangesResponse {
        val response = get("/v1/changes?since=$since", token)
        check(response.statusCode() == 200) { "pull failed: ${response.statusCode()}" }
        return SyncJson.decodeFromString(response.body().decodeToString())
    }

    fun songRecord(videoId: String, bytes: ByteArray?, at: Long = System.currentTimeMillis(), deleted: Boolean = false) = SyncRecord(
        type = RecordTypes.SONG,
        key = videoId,
        modifiedAt = at,
        deviceId = "ignored",
        deleted = deleted,
        fields = if (deleted) kotlinx.serialization.json.JsonObject(emptyMap()) else buildJsonObject {
            put("title", "Song")
            if (bytes != null) {
                put("audio", SyncJson.encodeToJsonElement(SongAudio.serializer(), SongAudio("m4a", bytes.size.toLong(), sha256(bytes))))
            }
        },
    )

    override fun close() {
        host.close()
        directory.deleteRecursively()
    }
}

internal inline fun withServer(block: (ServerFixture) -> Unit) {
    ServerFixture().use(block)
}

private fun HttpResponse<ByteArray>.text() = body().decodeToString()
private inline fun <reified T> HttpResponse<ByteArray>.json(): T = SyncJson.decodeFromString(text())

class HubServerSecurityTest {
    @Test
    fun `info needs no credentials and describes the hub`() = withServer { s ->
        val response = s.get("/v1/info")

        assertEquals(200, response.statusCode())
        val info = response.json<HubInfo>()
        assertEquals(s.host.hubId, info.hubId)
        assertEquals(HubKind.PC, info.kind)
        assertEquals("Test hub", info.name)
        assertEquals(Protocol.VERSION, info.protocol)
        assertTrue(kotlin.math.abs(info.serverTime - System.currentTimeMillis()) < 60_000)
    }

    @Test
    fun `a client that pinned a different certificate cannot talk to the hub`() = withServer { s ->
        val impostorPin = HubIdentity.generate().fingerprint
        val wrongClient = s.clientPinnedTo(impostorPin)

        assertFailsWith<IOException> {
            wrongClient.send(HttpRequest.newBuilder(URI.create(s.base + "/v1/info")).GET().build(), HttpResponse.BodyHandlers.ofString())
        }
    }

    @Test
    fun `there is no plaintext listener`() = withServer { s ->
        val plain = HttpClient.newBuilder().proxy(ProxySelector.of(null)).connectTimeout(Duration.ofSeconds(5)).build()

        assertFailsWith<IOException> {
            plain.send(
                HttpRequest.newBuilder(URI.create("http://127.0.0.1:${s.host.port}/v1/info")).GET().timeout(Duration.ofSeconds(5)).build(),
                HttpResponse.BodyHandlers.ofString(),
            )
        }
    }

    @Test
    fun `everything except info and pairing needs a device token`() = withServer { s ->
        listOf(
            s.get("/v1/changes"),
            s.post("/v1/changes", """{"records":[]}"""),
            s.get("/v1/blobs/dQw4w9WgXcQ.m4a"),
            s.head("/v1/blobs/dQw4w9WgXcQ.m4a"),
            s.put("/v1/blobs/dQw4w9WgXcQ.m4a", "x".toByteArray()),
            s.delete("/v1/devices/me"),
        ).forEach { response ->
            assertEquals(401, response.statusCode(), "${response.request().method()} ${response.request().uri().path}")
            assertEquals("Bearer", response.headers().firstValue("WWW-Authenticate").orElse(null))
        }
    }

    @Test
    fun `a wrong, malformed or empty token is refused`() = withServer { s ->
        val real = s.pair().deviceToken

        listOf("", "garbage", real + "x", real.dropLast(1), "Basic $real").forEach { bad ->
            val request = HttpRequest.newBuilder(URI.create(s.base + "/v1/changes")).GET().header("Authorization", bad).build()
            val response = s.client.send(request, HttpResponse.BodyHandlers.ofByteArray())
            assertEquals(401, response.statusCode(), "Authorization: '$bad'")
        }
        assertEquals(200, s.get("/v1/changes", real).statusCode())
    }

    @Test
    fun `a token in the URL is never accepted because URLs end up in logs`() = withServer { s ->
        val token = s.pair().deviceToken

        assertEquals(401, s.get("/v1/changes?token=$token").statusCode())
        assertEquals(401, s.get("/v1/changes?access_token=$token&Authorization=$token").statusCode())
    }

    @Test
    fun `a revoked device is locked out immediately`() = withServer { s ->
        val device = s.pair()
        assertEquals(200, s.get("/v1/changes", device.deviceToken).statusCode())

        s.host.revoke(device.deviceId)

        assertEquals(401, s.get("/v1/changes", device.deviceToken).statusCode())
    }

    @Test
    fun `a device can remove itself`() = withServer { s ->
        val device = s.pair()

        assertEquals(204, s.delete("/v1/devices/me", device.deviceToken).statusCode())

        assertEquals(401, s.get("/v1/changes", device.deviceToken).statusCode())
        assertTrue(s.host.devices().single().isRevoked)
    }

    @Test
    fun `error responses do not leak internals`() = withServer { s ->
        val token = s.pair().deviceToken
        val response = s.post("/v1/changes", "{ this is not json", token)

        assertEquals(400, response.statusCode())
        val error = response.json<ApiError>()
        assertEquals("invalid_json", error.error)
        assertFalse("Exception" in response.text() || "kotlinx" in response.text() || "\tat " in response.text())
    }
}

class HubServerPairingTest {
    @Test
    fun `pairing from a link yields a working device token`() = withServer { s ->
        val link = s.host.createPairingLink()

        // Everything a phone needs is in the link: the pin, the address and the code.
        assertEquals(s.host.fingerprint, link.fingerprint)
        assertEquals(s.host.hubId, link.hubId)
        val response = s.post("/v1/pair", SyncJson.encodeToString(PairRequest(link.token, "Pixel", "android")))

        assertEquals(200, response.statusCode())
        val paired = response.json<PairResponse>()
        assertEquals(s.host.hubId, paired.hubId)
        assertEquals("Test hub", paired.hubName)
        assertEquals(200, s.get("/v1/changes", paired.deviceToken).statusCode())
        assertEquals("Pixel", s.host.devices().single().name)
        assertFalse(link.token in response.text(), "the pairing code must not be echoed back")
    }

    @Test
    fun `a pairing code works once`() = withServer { s ->
        val link = s.host.createPairingLink()
        val body = SyncJson.encodeToString(PairRequest(link.token, "First", "test"))

        assertEquals(200, s.post("/v1/pair", body).statusCode())
        assertEquals(401, s.post("/v1/pair", body).statusCode())
        assertEquals(1, s.host.devices().size)
    }

    @Test
    fun `unknown, used and expired codes are indistinguishable`() = withServer { s ->
        val used = s.host.createPairingLink().token
        s.post("/v1/pair", SyncJson.encodeToString(PairRequest(used, "A", "test")))
        val expired = s.host.store.createPairingToken(ttlMs = -1)

        val responses = listOf(used, expired, "never-issued-code-1234").map {
            s.post("/v1/pair", SyncJson.encodeToString(PairRequest(it, "B", "test")))
        }

        assertTrue(responses.all { it.statusCode() == 401 })
        assertEquals(1, responses.map { it.text() }.toSet().size, "the error must not reveal which case it was")
    }

    @Test
    fun `repeated failures are rate limited, and the limit shows how long to wait`() = withServer { s ->
        val bad = SyncJson.encodeToString(PairRequest("wrong-code-wrong-code", "Attacker", "test"))
        repeat(10) { assertEquals(401, s.post("/v1/pair", bad).statusCode()) }

        val limited = s.post("/v1/pair", bad)

        assertEquals(429, limited.statusCode())
        assertTrue((limited.headers().firstValue("Retry-After").orElse("0")).toLong() > 0)
        // Even a correct code is held back while the limit applies, so guessing cannot be tested.
        val good = s.host.createPairingLink().token
        assertEquals(429, s.post("/v1/pair", SyncJson.encodeToString(PairRequest(good, "Me", "test"))).statusCode())
        assertTrue(s.host.devices().isEmpty())
    }

    @Test
    fun `successful pairings never count against the limit`() = withServer { s ->
        repeat(12) { index ->
            val link = s.host.createPairingLink()
            assertEquals(200, s.post("/v1/pair", SyncJson.encodeToString(PairRequest(link.token, "Device $index", "test"))).statusCode())
        }
        assertEquals(12, s.host.devices().size)
    }

    @Test
    fun `a malformed pairing request is rejected`() = withServer { s ->
        assertEquals(400, s.post("/v1/pair", "not json").statusCode())
        assertEquals(400, s.post("/v1/pair", """{"token":"x"}""").statusCode())
        assertEquals(413, s.post("/v1/pair", """{"token":"${"x".repeat(100_000)}","deviceName":"d","platform":"p"}""").statusCode())
    }
}

class HubServerSyncTest {
    @Test
    fun `records pushed by one device are pulled by another`() = withServer { s ->
        val phone = s.pair("Phone").deviceToken
        val laptop = s.pair("Laptop").deviceToken

        val pushed = s.push(phone, s.songRecord("aaaaaaaaaaa", bytes = null))
        val pulled = s.pull(laptop)

        assertEquals(PushStatus.ACCEPTED, pushed.results.single().status)
        assertEquals(listOf("aaaaaaaaaaa"), pulled.records.map { it.key })
        assertEquals(s.host.devices().first { it.name == "Phone" }.id, pulled.records.single().deviceId)
    }

    @Test
    fun `pulling resumes from a cursor`() = withServer { s ->
        val token = s.pair().deviceToken
        s.push(token, *(1..5).map { s.songRecord("video$it".padEnd(11, 'x'), null) }.toTypedArray())

        val first = s.get("/v1/changes?since=0&limit=2", token).json<ChangesResponse>()
        val rest = s.pull(token, first.nextSeq)

        assertEquals(2, first.records.size)
        assertTrue(first.hasMore)
        assertEquals(3, rest.records.size)
        assertFalse(rest.hasMore)
    }

    @Test
    fun `the loser of a conflict is told who won`() = withServer { s ->
        val a = s.pair("A").deviceToken
        val b = s.pair("B").deviceToken
        s.push(a, s.songRecord("aaaaaaaaaaa", null, at = System.currentTimeMillis()))

        val result = s.push(b, s.songRecord("aaaaaaaaaaa", null, at = 1_000)).results.single()

        assertEquals(PushStatus.SUPERSEDED, result.status)
        assertEquals(s.host.devices().first { it.name == "A" }.id, result.winner?.deviceId)
    }

    @Test
    fun `a song with audio the hub lacks is reported as needed until the file arrives`() = withServer { s ->
        val token = s.pair().deviceToken
        val audio = ByteArray(5000) { (it % 200).toByte() }
        val record = s.songRecord("aaaaaaaaaaa", audio)

        assertEquals(listOf("aaaaaaaaaaa.m4a"), s.push(token, record).needBlobs)

        assertEquals(204, s.put("/v1/blobs/aaaaaaaaaaa.m4a", audio, token = token).statusCode())
        assertEquals(emptyList(), s.push(token, record).needBlobs, "the same record again no longer needs its file")
    }

    @Test
    fun `a stored file with the wrong content is still reported as needed`() = withServer { s ->
        val token = s.pair().deviceToken
        val real = ByteArray(1000) { 1 }
        File(s.host.config.blobDir, "aaaaaaaaaaa.m4a").writeBytes(ByteArray(1000) { 2 }) // stale or corrupt copy

        assertEquals(listOf("aaaaaaaaaaa.m4a"), s.push(token, s.songRecord("aaaaaaaaaaa", real)).needBlobs)
    }

    @Test
    fun `deleting a song removes its audio from the hub`() = withServer { s ->
        val token = s.pair().deviceToken
        val audio = "audio".toByteArray()
        s.push(token, s.songRecord("aaaaaaaaaaa", audio, at = 1_000))
        s.put("/v1/blobs/aaaaaaaaaaa.m4a", audio, token = token)
        assertEquals(200, s.get("/v1/blobs/aaaaaaaaaaa.m4a", token).statusCode())

        s.push(token, s.songRecord("aaaaaaaaaaa", null, at = 2_000, deleted = true))

        assertEquals(404, s.get("/v1/blobs/aaaaaaaaaaa.m4a", token).statusCode())
    }

    @Test
    fun `a delete that loses a conflict does not remove the audio`() = withServer { s ->
        val a = s.pair("A").deviceToken
        val b = s.pair("B").deviceToken
        val audio = "audio".toByteArray()
        s.push(a, s.songRecord("aaaaaaaaaaa", audio, at = System.currentTimeMillis()))
        s.put("/v1/blobs/aaaaaaaaaaa.m4a", audio, token = a)

        val result = s.push(b, s.songRecord("aaaaaaaaaaa", null, at = 1_000, deleted = true)).results.single()

        assertEquals(PushStatus.SUPERSEDED, result.status)
        assertEquals(200, s.get("/v1/blobs/aaaaaaaaaaa.m4a", a).statusCode())
    }

    @Test
    fun `bad pushes are refused with a clear error and apply nothing`() = withServer { s ->
        val token = s.pair().deviceToken

        val unknownType = s.post("/v1/changes", SyncJson.encodeToString(PushRequest(listOf(SyncRecord("bogus", "k", 1, "d")))), token)
        val tooBig = s.post("/v1/changes", "x".repeat((Protocol.MAX_CHANGES_BODY_BYTES + 1).toInt()), token)

        assertEquals(400, unknownType.statusCode())
        assertEquals("invalid_record", unknownType.json<ApiError>().error)
        assertEquals(413, tooBig.statusCode())
        assertTrue(s.pull(token).records.isEmpty())
    }
}

class HubServerBlobTest {
    private val name = "dQw4w9WgXcQ.m4a"

    @Test
    fun `a file round trips with its hash as the ETag`() = withServer { s ->
        val token = s.pair().deviceToken
        val audio = ByteArray(300_000) { (it * 7 % 256).toByte() }

        assertEquals(204, s.put("/v1/blobs/$name", audio, token = token).statusCode())
        val response = s.get("/v1/blobs/$name", token)

        assertEquals(200, response.statusCode())
        assertContentEquals(audio, response.body())
        assertEquals("\"${sha256(audio)}\"", response.headers().firstValue("ETag").orElse(null))
        assertEquals("audio/mp4", response.headers().firstValue("Content-Type").orElse(null))
    }

    @Test
    fun `head reports size and hash without sending the file`() = withServer { s ->
        val token = s.pair().deviceToken
        val audio = ByteArray(10_000) { 3 }
        s.put("/v1/blobs/$name", audio, token = token)

        val response = s.head("/v1/blobs/$name", token)

        assertEquals(200, response.statusCode())
        assertEquals(0, response.body().size)
        assertEquals("10000", response.headers().firstValue("Content-Length").orElse(null))
        assertEquals(sha256(audio), response.headers().firstValue("X-Content-SHA256").orElse(null))
    }

    @Test
    fun `a range request returns just that part so a download can resume`() = withServer { s ->
        val token = s.pair().deviceToken
        val audio = ByteArray(20_000) { (it % 251).toByte() }
        s.put("/v1/blobs/$name", audio, token = token)

        val response = s.get("/v1/blobs/$name", token, mapOf("Range" to "bytes=5000-5999"))

        assertEquals(206, response.statusCode())
        assertContentEquals(audio.copyOfRange(5000, 6000), response.body())
        assertEquals("bytes 5000-5999/20000", response.headers().firstValue("Content-Range").orElse(null))
        val tail = s.get("/v1/blobs/$name", token, mapOf("Range" to "bytes=19000-"))
        assertContentEquals(audio.copyOfRange(19000, 20000), tail.body())
    }

    @Test
    fun `a missing file is a 404`() = withServer { s ->
        val token = s.pair().deviceToken

        assertEquals(404, s.get("/v1/blobs/$name", token).statusCode())
        assertEquals(404, s.head("/v1/blobs/$name", token).statusCode())
    }

    @Test
    fun `an upload whose content does not match its hash is rejected and stores nothing`() = withServer { s ->
        val token = s.pair().deviceToken

        val response = s.put("/v1/blobs/$name", "real bytes".toByteArray(), sha = sha256("other bytes".toByteArray()), token = token)

        assertEquals(422, response.statusCode())
        assertEquals("hash_mismatch", response.json<ApiError>().error)
        assertEquals(404, s.get("/v1/blobs/$name", token).statusCode())
        assertEquals(emptyList(), s.host.config.blobDir.list()!!.toList(), "no temp file may be left behind")
    }

    @Test
    fun `an upload must say what its hash is`() = withServer { s ->
        val token = s.pair().deviceToken

        assertEquals(400, s.put("/v1/blobs/$name", "x".toByteArray(), sha = null, token = token).statusCode())
        assertEquals(400, s.put("/v1/blobs/$name", "x".toByteArray(), sha = "not-hex", token = token).statusCode())
        assertEquals(404, s.get("/v1/blobs/$name", token).statusCode())
    }

    @Test
    fun `an upload without a length is refused`() = withServer { s ->
        val token = s.pair().deviceToken
        val unknownLength = HttpRequest.BodyPublishers.ofInputStream { ByteArrayInputStream("streamed".toByteArray()) }

        val response = s.send(
            HttpRequest.newBuilder(URI.create(s.base + "/v1/blobs/$name")).header("X-Content-SHA256", sha256("streamed".toByteArray())).PUT(unknownLength),
            token,
        )

        assertEquals(411, response.statusCode())
        assertEquals(404, s.get("/v1/blobs/$name", token).statusCode())
    }

    @Test
    fun `hostile file names cannot reach outside the audio folder`() = withServer { s ->
        val token = s.pair().deviceToken
        File(s.directory, "secret.m4a").writeText("not for you")
        File(s.host.config.blobDir, "dQw4w9WgXcQ.m4a").writeText("legit")

        listOf("..%2Fsecret.m4a", "%2e%2e%2fsecret.m4a", "..%5Csecret.m4a", "hub.db", "%2Fetc%2Fpasswd", ".hidden.m4a", "dQw4w9WgXcQ").forEach { hostile ->
            val get = s.get("/v1/blobs/$hostile", token)
            val put = s.put("/v1/blobs/$hostile", "pwned".toByteArray(), token = token)
            assertTrue(get.statusCode() in 400..404, "GET $hostile -> ${get.statusCode()}")
            assertTrue(put.statusCode() in 400..404, "PUT $hostile -> ${put.statusCode()}")
            assertFalse("not for you" in get.text(), "GET $hostile leaked a file")
        }
        assertEquals("not for you", File(s.directory, "secret.m4a").readText())
        assertTrue(File(s.directory, "hub.db").length() > 0, "the database was not overwritten")
        assertEquals("legit", File(s.host.config.blobDir, "dQw4w9WgXcQ.m4a").readText())
    }

    @Test
    fun `a file the host app wrote itself is served and hashed`() = withServer { s ->
        // On a PC host the app's own downloader puts files straight into the audio folder.
        val token = s.pair().deviceToken
        val audio = "downloaded by the host app".toByteArray()
        File(s.host.config.blobDir, name).writeBytes(audio)

        val response = s.get("/v1/blobs/$name", token)

        assertContentEquals(audio, response.body())
        assertEquals("\"${sha256(audio)}\"", response.headers().firstValue("ETag").orElse(null))
        assertNotEquals(null, s.host.store.cachedBlobHash(name, audio.size.toLong(), File(s.host.config.blobDir, name).lastModified()))
    }
}
