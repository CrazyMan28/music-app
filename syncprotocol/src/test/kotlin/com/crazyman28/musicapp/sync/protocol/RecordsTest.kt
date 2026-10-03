package com.crazyman28.musicapp.sync.protocol

import kotlinx.serialization.encodeToString
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.buildJsonObject
import kotlinx.serialization.json.put
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFailsWith
import kotlin.test.assertFalse
import kotlin.test.assertNull
import kotlin.test.assertTrue

class RecordVersionTest {
    @Test
    fun `later modification wins`() {
        assertTrue(RecordVersion(200, "a") > RecordVersion(100, "z"))
        assertTrue(RecordVersion(200, "a").isNewerThan(RecordVersion(100, "z")))
        assertFalse(RecordVersion(100, "z").isNewerThan(RecordVersion(200, "a")))
    }

    @Test
    fun `same instant is broken by device id so every device picks the same winner`() {
        val a = RecordVersion(100, "device-a")
        val b = RecordVersion(100, "device-b")

        assertTrue(b.isNewerThan(a))
        assertFalse(a.isNewerThan(b))
    }

    @Test
    fun `an identical version is not newer so re-pushing is idempotent`() {
        val v = RecordVersion(100, "device-a")

        assertFalse(v.isNewerThan(RecordVersion(100, "device-a")))
    }

    @Test
    fun `anything is newer than nothing`() {
        assertTrue(RecordVersion(0, "").isNewerThan(null))
    }

    @Test
    fun `future timestamps are clamped but past ones are left alone`() {
        val now = 1_000_000L
        val limit = now + Protocol.MAX_FUTURE_SKEW_MS

        assertEquals(limit, clampModifiedAt(now + 10 * Protocol.MAX_FUTURE_SKEW_MS, now))
        assertEquals(limit, clampModifiedAt(limit, now))
        assertEquals(500L, clampModifiedAt(500L, now))
        assertEquals(0L, clampModifiedAt(-5L, now))
    }
}

class RecordClockTest {
    @Test
    fun `stamps follow the wall clock`() {
        var wall = 1_000L
        val clock = RecordClock(wallClock = { wall })

        assertEquals(1_000L, clock.next())
        wall = 5_000L
        assertEquals(5_000L, clock.next())
    }

    @Test
    fun `stamps keep increasing when the wall clock stands still or goes backwards`() {
        var wall = 5_000L
        val clock = RecordClock(wallClock = { wall })

        assertEquals(5_000L, clock.next())
        assertEquals(5_001L, clock.next())
        wall = 100L
        assertEquals(5_002L, clock.next())
    }

    @Test
    fun `an edit made after seeing a remote record from a faster clock still wins`() {
        val clock = RecordClock(wallClock = { 1_000L })

        clock.observe(9_000L)

        assertEquals(9_001L, clock.next())
    }

    @Test
    fun `observing an older remote record changes nothing`() {
        val clock = RecordClock(wallClock = { 1_000L }, initialFloor = 2_000L)

        clock.observe(10L)

        assertEquals(2_000L, clock.floor())
    }
}

class RecordKeysTest {
    @Test
    fun `multi part keys round trip`() {
        val key = RecordKeys.join("playlist-1", "dQw4w9WgXcQ")

        assertEquals(listOf("playlist-1", "dQw4w9WgXcQ"), RecordKeys.split(key))
    }

    @Test
    fun `a single part key is unchanged`() {
        assertEquals(RecordKeys.LIKED_PLAYLIST, RecordKeys.join(RecordKeys.LIKED_PLAYLIST))
        assertEquals(listOf("abc"), RecordKeys.split("abc"))
    }

    @Test
    fun `a part containing the separator is rejected because it would be ambiguous`() {
        assertFailsWith<IllegalArgumentException> { RecordKeys.join("a\u001Fb", "c") }
        assertFailsWith<IllegalArgumentException> { RecordKeys.join() }
    }
}

class SyncJsonTest {
    @Test
    fun `a record survives a round trip`() {
        val record = SyncRecord(
            type = RecordTypes.SONG,
            key = "dQw4w9WgXcQ",
            modifiedAt = 1_700_000_000_000,
            deviceId = "phone",
            fields = buildJsonObject {
                put("title", "Never Gonna Give You Up")
                put("durationMs", 213_000)
            },
        )

        val decoded = SyncJson.decodeFromString<SyncRecord>(SyncJson.encodeToString(record))

        assertEquals(record, decoded)
    }

    @Test
    fun `defaults are written so a reader never depends on them`() {
        val json = SyncJson.encodeToString(SyncRecord("song", "k", 1, "d"))

        assertTrue("\"deleted\":false" in json, json)
        assertTrue("\"seq\":0" in json, json)
    }

    @Test
    fun `unknown fields from a newer peer are ignored`() {
        val decoded = SyncJson.decodeFromString<SyncRecord>(
            """{"type":"song","key":"k","modifiedAt":1,"deviceId":"d","somethingNew":{"a":1}}""",
        )

        assertEquals("k", decoded.key)
        assertFalse(decoded.deleted)
    }

    @Test
    fun `a tombstone carries no fields`() {
        val tombstone = SyncRecord("song", "k", 1, "d", deleted = true)

        assertTrue(tombstone.fields.isEmpty())
        assertEquals(RecordVersion(1, "d"), tombstone.version)
    }

    @Test
    fun `secrets are redacted from the string form of pairing messages`() {
        assertFalse("hunter2-secret" in PairRequest("hunter2-secret", "Phone", "android").toString())
        assertFalse("hunter2-secret" in PairResponse("id", "hunter2-secret", "hub", "Home").toString())
    }

    @Test
    fun `all record types are listed`() {
        assertEquals(8, RecordTypes.ALL.size)
        assertNull(RecordTypes.ALL.firstOrNull { it.isBlank() })
        assertEquals(JsonPrimitive("x"), buildJsonObject { put("a", "x") }["a"])
    }
}

class BlobNamesTest {
    @Test
    fun `plain names are accepted`() {
        assertEquals("dQw4w9WgXcQ" to "m4a", BlobNames.parse("dQw4w9WgXcQ.m4a"))
        assertEquals("a_b-c1234" to "webm", BlobNames.parse("a_b-c1234.webm"))
        assertEquals("dQw4w9WgXcQ.opus", BlobNames.of("dQw4w9WgXcQ", "opus"))
    }

    @Test
    fun `path traversal and other hostile names are rejected`() {
        listOf(
            "../etc/passwd.m4a",
            "..%2Fx.m4a",
            "a/b.m4a",
            "a\\b.m4a",
            "dQw4w9WgXcQ.m4a/../../x",
            ".m4a",
            "dQw4w9WgXcQ",
            "dQw4w9WgXcQ.",
            "dQw4w9WgXcQ.M4A",
            "dQw4w9WgXcQ.toolong",
            "short.m4a",
            "x".repeat(33) + ".m4a",
            "dQw4w9WgXcQ.m4a\u0000",
            "dQw4w9 gXcQ.m4a",
            "",
        ).forEach { assertNull(BlobNames.parse(it), "should reject '$it'") }
    }

    @Test
    fun `building a name from bad parts fails`() {
        assertFailsWith<IllegalArgumentException> { BlobNames.of("../x", "m4a") }
        assertFailsWith<IllegalArgumentException> { BlobNames.of("dQw4w9WgXcQ", "M4A") }
    }

    @Test
    fun `sha256 must be 64 lowercase hex characters`() {
        assertTrue(BlobNames.isValidSha256("a".repeat(64)))
        assertFalse(BlobNames.isValidSha256("A".repeat(64)))
        assertFalse(BlobNames.isValidSha256("a".repeat(63)))
        assertFalse(BlobNames.isValidSha256("g".repeat(64)))
    }
}
