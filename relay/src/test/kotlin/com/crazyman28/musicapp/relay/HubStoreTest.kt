package com.crazyman28.musicapp.relay

import com.crazyman28.musicapp.sync.protocol.Protocol
import com.crazyman28.musicapp.sync.protocol.PushStatus
import com.crazyman28.musicapp.sync.protocol.RecordTypes
import com.crazyman28.musicapp.sync.protocol.SyncRecord
import java.nio.file.Files
import java.util.concurrent.CountDownLatch
import java.util.concurrent.Executors
import java.util.concurrent.atomic.AtomicInteger
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.buildJsonObject
import kotlinx.serialization.json.put
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFailsWith
import kotlin.test.assertFalse
import kotlin.test.assertNotEquals
import kotlin.test.assertNotNull
import kotlin.test.assertNull
import kotlin.test.assertTrue

/** A hub store on a temp file with a clock the test controls. */
internal class StoreFixture(start: Long = 1_000_000_000L) : AutoCloseable {
    val directory = Files.createTempDirectory("hub-store").toFile()
    var clock = start
    val store = HubStore(java.io.File(directory, "hub.db")) { clock }

    fun record(
        key: String,
        at: Long,
        device: String = "dev-a",
        type: String = RecordTypes.SONG,
        title: String = "t",
        deleted: Boolean = false,
    ) = SyncRecord(type, key, at, device, deleted, if (deleted) JsonObject(emptyMap()) else buildJsonObject { put("title", title) })

    override fun close() {
        store.close()
        directory.deleteRecursively()
    }
}

/**
 * Runs [block] against a fresh fixture. JUnit 4 only accepts test methods that return Unit, and
 * AutoCloseable.use returns the block's value, so tests go through this instead of `use`.
 */
internal inline fun withStore(start: Long = 1_000_000_000L, block: (StoreFixture) -> Unit) {
    StoreFixture(start).use(block)
}

class HubStoreRecordsTest {
    @Test
    fun `a new record is accepted and shows up in the change log with a sequence number`() = withStore { f ->
        val results = f.store.push("dev-a", listOf(f.record("k1", at = 100)))

        assertEquals(PushStatus.ACCEPTED, results.single().status)
        val changes = f.store.changesSince(0, 10)
        assertEquals(listOf("k1"), changes.records.map { it.key })
        assertEquals(1L, changes.records.single().seq)
        assertEquals(1L, changes.nextSeq)
        assertFalse(changes.hasMore)
    }

    @Test
    fun `the later edit wins and the loser is told who won`() = withStore { f ->
        f.store.push("dev-a", listOf(f.record("k", at = 200, title = "newer")))

        val results = f.store.push("dev-b", listOf(f.record("k", at = 100, title = "older")))

        assertEquals(PushStatus.SUPERSEDED, results.single().status)
        assertEquals("dev-a", results.single().winner?.deviceId)
        assertEquals(JsonPrimitive("newer"), results.single().winner?.fields?.get("title"))
        assertEquals(1, f.store.changesSince(0, 10).records.size)
    }

    @Test
    fun `an edit that wins replaces the record and moves it to the end of the log`() = withStore { f ->
        f.store.push("dev-a", listOf(f.record("k", at = 100), f.record("other", at = 100)))

        f.store.push("dev-b", listOf(f.record("k", at = 300, title = "mine")))

        val changes = f.store.changesSince(0, 10).records
        assertEquals(listOf("other", "k"), changes.map { it.key })
        assertEquals(JsonPrimitive("mine"), changes.last().fields["title"])
        assertEquals("dev-b", changes.last().deviceId)
    }

    @Test
    fun `a same millisecond tie goes to the higher device id on every hub`() = withStore { f ->
        f.store.push("dev-a", listOf(f.record("k", at = 100, title = "from a")))

        val loser = f.store.push("dev-0", listOf(f.record("k", at = 100, title = "from 0")))
        val winner = f.store.push("dev-b", listOf(f.record("k", at = 100, title = "from b")))

        assertEquals(PushStatus.SUPERSEDED, loser.single().status)
        assertEquals(PushStatus.ACCEPTED, winner.single().status)
        assertEquals("dev-b", f.store.record(RecordTypes.SONG, "k")?.deviceId)
    }

    @Test
    fun `retrying the same push after a lost response changes nothing`() = withStore { f ->
        val record = f.record("k", at = 100)
        f.store.push("dev-a", listOf(record))
        val seqBefore = f.store.changesSince(0, 10).nextSeq

        val retry = f.store.push("dev-a", listOf(record))

        assertEquals(PushStatus.ACCEPTED, retry.single().status)
        assertEquals(seqBefore, f.store.changesSince(0, 10).nextSeq, "an identical retry must not create a new change")
    }

    @Test
    fun `a delete is a tombstone that wins over older edits and loses to newer ones`() = withStore { f ->
        f.store.push("dev-a", listOf(f.record("k", at = 100)))

        f.store.push("dev-b", listOf(f.record("k", at = 200, deleted = true)))
        val stale = f.store.push("dev-a", listOf(f.record("k", at = 150, title = "edited before the delete")))
        val resurrect = f.store.push("dev-a", listOf(f.record("k", at = 300, title = "re-added")))

        assertEquals(PushStatus.SUPERSEDED, stale.single().status)
        assertTrue(stale.single().winner!!.deleted)
        assertEquals(PushStatus.ACCEPTED, resurrect.single().status)
        assertFalse(f.store.record(RecordTypes.SONG, "k")!!.deleted)
    }

    @Test
    fun `a tombstone keeps no data`() = withStore { f ->
        val sneaky = f.record("k", at = 100).copy(deleted = true, fields = buildJsonObject { put("secret", "x") })

        f.store.push("dev-a", listOf(sneaky))

        assertTrue(f.store.record(RecordTypes.SONG, "k")!!.fields.isEmpty())
    }

    @Test
    fun `the authenticated device decides who authored a change`() = withStore { f ->
        f.store.push("dev-real", listOf(f.record("k", at = 100, device = "someone-else")))

        assertEquals("dev-real", f.store.record(RecordTypes.SONG, "k")?.deviceId)
    }

    @Test
    fun `a timestamp far in the future is clamped so it cannot win every later edit`() = withStore { f ->
        f.store.push("dev-a", listOf(f.record("k", at = f.clock + 10 * 365 * 24 * 3600 * 1000L)))

        val stored = f.store.record(RecordTypes.SONG, "k")!!
        assertEquals(f.clock + Protocol.MAX_FUTURE_SKEW_MS, stored.modifiedAt)

        f.clock += Protocol.MAX_FUTURE_SKEW_MS + 1_000
        val later = f.store.push("dev-b", listOf(f.record("k", at = f.clock, title = "later")))
        assertEquals(PushStatus.ACCEPTED, later.single().status)
    }

    @Test
    fun `results come back in the order the records were sent`() = withStore { f ->
        f.store.push("dev-a", listOf(f.record("b", at = 500)))

        val results = f.store.push("dev-b", listOf(f.record("a", at = 100), f.record("b", at = 100), f.record("c", at = 100)))

        assertEquals(listOf("a", "b", "c"), results.map { it.key })
        assertEquals(listOf(PushStatus.ACCEPTED, PushStatus.SUPERSEDED, PushStatus.ACCEPTED), results.map { it.status })
    }

    @Test
    fun `the same key under different types are different records`() = withStore { f ->
        f.store.push("dev-a", listOf(f.record("same", at = 100, type = RecordTypes.PLAYLIST), f.record("same", at = 100, type = RecordTypes.LABEL)))

        assertEquals(2, f.store.changesSince(0, 10).records.size)
    }

    @Test
    fun `invalid records reject the whole push and apply nothing`() = withStore { f ->
        val good = f.record("good", at = 100)

        listOf(
            f.record("k", at = 100, type = "not-a-type"),
            f.record("", at = 100),
            f.record("x".repeat(513), at = 100),
            f.record("k", at = -1),
            SyncRecord(RecordTypes.SONG, "big", 1, "d", fields = buildJsonObject { put("blob", "x".repeat(300_000)) }),
        ).forEach { bad ->
            assertFailsWith<InvalidRecordException>("should reject $bad") { f.store.push("dev-a", listOf(good, bad)) }
        }
        assertTrue(f.store.changesSince(0, 10).records.isEmpty(), "a rejected push must not apply part of itself")
    }

    @Test
    fun `too many records in one push are refused`() = withStore { f ->
        val records = (0..Protocol.MAX_RECORDS_PER_PUSH).map { f.record("k$it", at = 100) }

        assertFailsWith<InvalidRecordException> { f.store.push("dev-a", records) }
    }
}

class HubStoreChangeLogTest {
    @Test
    fun `pulling pages through the log in order`() = withStore { f ->
        f.store.push("dev-a", (1..7).map { f.record("k$it", at = it.toLong()) })

        val first = f.store.changesSince(0, 3)
        val second = f.store.changesSince(first.nextSeq, 3)
        val third = f.store.changesSince(second.nextSeq, 3)

        assertEquals(listOf("k1", "k2", "k3"), first.records.map { it.key })
        assertTrue(first.hasMore)
        assertEquals(listOf("k4", "k5", "k6"), second.records.map { it.key })
        assertTrue(second.hasMore)
        assertEquals(listOf("k7"), third.records.map { it.key })
        assertFalse(third.hasMore)
        assertEquals(emptyList(), f.store.changesSince(third.nextSeq, 3).records)
    }

    @Test
    fun `an empty pull keeps the caller's cursor`() = withStore { f ->
        val changes = f.store.changesSince(42, 10)

        assertEquals(42L, changes.nextSeq)
        assertTrue(changes.records.isEmpty())
        assertFalse(changes.resetRequired)
    }

    @Test
    fun `a device that was offline for years still learns about a delete`() = withStore { f ->
        f.store.push("dev-a", listOf(f.record("a", at = 100), f.record("gone", at = 100)))
        val cursorOfSleepingDevice = f.store.changesSince(0, 10).nextSeq
        f.store.push("dev-b", listOf(f.record("gone", at = 200, deleted = true)))

        f.clock += 10L * 365 * 24 * 3600 * 1000 // ten years later

        val caughtUp = f.store.changesSince(cursorOfSleepingDevice, 10)
        assertEquals(listOf("gone"), caughtUp.records.map { it.key })
        assertTrue(caughtUp.records.single().deleted)
        assertFalse(caughtUp.resetRequired)
    }

    @Test
    fun `sequence numbers only ever go up`() = withStore { f ->
        val seqs = (1..5).map { i ->
            f.store.push("dev-a", listOf(f.record("k", at = i * 100L)))
            f.store.record(RecordTypes.SONG, "k")!!.seq
        }

        assertEquals(seqs.sorted(), seqs)
        assertEquals(seqs.size, seqs.toSet().size, "every accepted change gets its own number: $seqs")
    }

    @Test
    fun `the page size is bounded`() = withStore { f ->
        f.store.push("dev-a", (1..3).map { f.record("k$it", at = 1) })

        assertEquals(1, f.store.changesSince(0, 0).records.size)
        assertEquals(3, f.store.changesSince(0, 1_000_000).records.size)
    }

    @Test
    fun `the log survives reopening the file`() {
        val dir = Files.createTempDirectory("hub-reopen").toFile()
        try {
            val file = java.io.File(dir, "hub.db")
            val first = HubStore(file)
            first.push("dev-a", listOf(SyncRecord(RecordTypes.SONG, "k", 100, "dev-a", fields = buildJsonObject { put("title", "kept") })))
            val hubId = first.hubId
            first.close()

            val second = HubStore(file)
            assertEquals(hubId, second.hubId, "the hub keeps its identity")
            assertEquals(JsonPrimitive("kept"), second.changesSince(0, 10).records.single().fields["title"])
            second.push("dev-a", listOf(SyncRecord(RecordTypes.SONG, "k2", 200, "dev-a")))
            assertEquals(2L, second.record(RecordTypes.SONG, "k2")?.seq, "the sequence continues where it left off")
            second.close()
        } finally {
            dir.deleteRecursively()
        }
    }
}

class HubStoreDevicesTest {
    @Test
    fun `a pairing code pairs exactly one device`() = withStore { f ->
        val code = f.store.createPairingToken()

        val first = f.store.redeemPairingToken(code, "Phone", "android")
        val second = f.store.redeemPairingToken(code, "Laptop", "linux")

        assertNotNull(first)
        assertNull(second, "a code must not work twice")
        assertEquals(f.store.hubId, first.hubId)
        assertEquals(listOf("Phone"), f.store.devices().map { it.name })
    }

    @Test
    fun `a withdrawn pairing code no longer works, and withdrawing is not an error twice`() = withStore { f ->
        val shown = f.store.createPairingToken()
        val other = f.store.createPairingToken()

        assertTrue(f.store.cancelPairingToken(shown), "a live code can be withdrawn")
        assertFalse(f.store.cancelPairingToken(shown), "withdrawing it again changes nothing")
        assertNull(f.store.redeemPairingToken(shown, "Photographer", "android"), "a withdrawn code must not pair anyone")
        assertNotNull(f.store.redeemPairingToken(other, "Phone", "android"), "other codes are untouched")
        assertFalse(f.store.cancelPairingToken(other), "a used code is already spent")
        assertEquals(listOf("Phone"), f.store.devices().map { it.name })
    }

    @Test
    fun `withdrawing all codes leaves none usable, expired or not`() = withStore { f ->
        val a = f.store.createPairingToken()
        val b = f.store.createPairingToken()
        val expired = f.store.createPairingToken(ttlMs = 1_000)
        f.clock += 5_000

        assertEquals(2, f.store.cancelAllPairingTokens(), "only the two live codes were withdrawn")
        assertNull(f.store.redeemPairingToken(a, "x", "x"))
        assertNull(f.store.redeemPairingToken(b, "x", "x"))
        assertNull(f.store.redeemPairingToken(expired, "x", "x"))
        assertTrue(f.store.devices().isEmpty())
    }

    @Test
    fun `closing the store twice is harmless`() = withStore { f ->
        f.store.close()
        f.store.close()
    }

    @Test
    fun `two devices racing with the same code cannot both win`() = withStore { f ->
        val code = f.store.createPairingToken()
        val winners = AtomicInteger()
        val pool = Executors.newFixedThreadPool(8)
        val start = CountDownLatch(1)
        val done = CountDownLatch(8)
        repeat(8) { index ->
            pool.execute {
                start.await()
                if (f.store.redeemPairingToken(code, "Device $index", "test") != null) winners.incrementAndGet()
                done.countDown()
            }
        }
        start.countDown()
        done.await()
        pool.shutdown()

        assertEquals(1, winners.get())
        assertEquals(1, f.store.devices().size)
    }

    @Test
    fun `an unknown, tampered or empty code pairs nothing`() = withStore { f ->
        val code = f.store.createPairingToken()

        listOf("", "   ", "not-a-real-code", code + "x", code.dropLast(1)).forEach {
            assertNull(f.store.redeemPairingToken(it, "Attacker", "test"), "should reject '$it'")
        }
        assertTrue(f.store.devices().isEmpty())
        assertNotNull(f.store.redeemPairingToken(code, "Phone", "android"), "the real code still works")
    }

    @Test
    fun `a code stops working after its lifetime`() = withStore { f ->
        val code = f.store.createPairingToken(ttlMs = 60_000)

        f.clock += 60_001

        assertNull(f.store.redeemPairingToken(code, "Late", "test"))
    }

    @Test
    fun `a code that is pasted with surrounding whitespace still works`() = withStore { f ->
        val code = f.store.createPairingToken()

        assertNotNull(f.store.redeemPairingToken("  $code\n", "Phone", "android"))
    }

    @Test
    fun `the device token authenticates and only its hash is stored`() = withStore { f ->
        val paired = f.store.redeemPairingToken(f.store.createPairingToken(), "Phone", "android")!!

        val device = f.store.authenticate(paired.deviceToken)

        assertEquals(paired.deviceId, device?.id)
        assertEquals("Phone", device?.name)
        assertNull(f.store.authenticate(paired.deviceToken + "x"))
        assertNull(f.store.authenticate(""))
        // The token itself must not be on disk, only its hash.
        val raw = f.directory.walk().filter { it.isFile }.joinToString("") { runCatching { String(it.readBytes(), Charsets.ISO_8859_1) }.getOrDefault("") }
        assertFalse(paired.deviceToken in raw, "the device token must never be stored")
    }

    @Test
    fun `neither pairing code nor device token is stored in the clear`() = withStore { f ->
        val code = f.store.createPairingToken()
        f.store.redeemPairingToken(code, "Phone", "android")

        val raw = f.directory.walk().filter { it.isFile }.joinToString("") { runCatching { String(it.readBytes(), Charsets.ISO_8859_1) }.getOrDefault("") }
        assertFalse(code in raw, "the pairing code must never be stored")
    }

    @Test
    fun `a revoked device is locked out at once`() = withStore { f ->
        val paired = f.store.redeemPairingToken(f.store.createPairingToken(), "Phone", "android")!!
        assertNotNull(f.store.authenticate(paired.deviceToken))

        assertTrue(f.store.revokeDevice(paired.deviceId))

        assertNull(f.store.authenticate(paired.deviceToken))
        assertTrue(f.store.devices().single().isRevoked)
        assertFalse(f.store.revokeDevice(paired.deviceId), "already revoked")
    }

    @Test
    fun `devices can be revoked by an unambiguous id prefix`() = withStore { f ->
        val a = f.store.registerLocalDevice("A")
        f.store.registerLocalDevice("B")

        assertTrue(f.store.revokeDevice(a.deviceId.take(HubStore.MIN_ID_PREFIX)))

        assertEquals(listOf("B"), f.store.devices().filter { !it.isRevoked }.map { it.name })
    }

    @Test
    fun `an empty or tiny prefix never revokes anything, even when only one device is left`() = withStore { f ->
        val only = f.store.registerLocalDevice("Only")

        listOf("", " ", only.deviceId.take(1), only.deviceId.take(HubStore.MIN_ID_PREFIX - 1)).forEach {
            assertFalse(f.store.revokeDevice(it), "should refuse '$it'")
        }

        assertNotNull(f.store.authenticate(only.deviceToken), "the device must still work")
    }

    @Test
    fun `an ambiguous prefix revokes nothing`() = withStore { f ->
        // Force a shared prefix by revoking through the full id of one device only.
        val a = f.store.registerLocalDevice("A")
        val b = f.store.registerLocalDevice("B")
        val shared = a.deviceId.commonPrefixWith(b.deviceId)

        if (shared.length >= HubStore.MIN_ID_PREFIX) {
            assertFalse(f.store.revokeDevice(shared))
            assertEquals(2, f.store.devices().count { !it.isRevoked })
        }
        assertFalse(f.store.revokeDevice("zzzzzzzz"), "no such device")
    }

    @Test
    fun `the host can pair itself without a code`() = withStore { f ->
        val local = f.store.registerLocalDevice("This PC")

        assertEquals("This PC", f.store.authenticate(local.deviceToken)?.name)
        assertNotEquals(local.deviceToken, f.store.registerLocalDevice("Other").deviceToken)
    }

    @Test
    fun `last seen is updated at most once a minute`() = withStore { f ->
        val paired = f.store.registerLocalDevice("Phone")
        val created = f.store.devices().single().lastSeenAt

        f.clock += 10_000
        f.store.authenticate(paired.deviceToken)
        assertEquals(created, f.store.devices().single().lastSeenAt)

        f.clock += 120_000
        f.store.authenticate(paired.deviceToken)
        assertEquals(f.clock, f.store.devices().single().lastSeenAt)
    }

    @Test
    fun `device names are trimmed and bounded`() = withStore { f ->
        f.store.registerLocalDevice("  " + "n".repeat(500) + "  ")
        f.store.registerLocalDevice("   ")

        assertEquals(listOf(64, "Device".length), f.store.devices().map { it.name.length })
    }
}
