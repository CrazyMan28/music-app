package com.crazyman28.musicapp.sync.protocol

/**
 * Orders two versions of the same record: the later [modifiedAt] wins, and when two devices stamp
 * the very same millisecond the [deviceId] breaks the tie, so every device and the hub pick the
 * same winner without talking to each other.
 */
data class RecordVersion(val modifiedAt: Long, val deviceId: String) : Comparable<RecordVersion> {
    override fun compareTo(other: RecordVersion): Int {
        val byTime = modifiedAt.compareTo(other.modifiedAt)
        return if (byTime != 0) byTime else deviceId.compareTo(other.deviceId)
    }

    /** True when this version should replace [current] (which may not exist yet). */
    fun isNewerThan(current: RecordVersion?): Boolean = current == null || this > current
}

/** A device clock far in the future would win every later conflict; the hub caps what it accepts. */
fun clampModifiedAt(modifiedAt: Long, nowMs: Long, maxFutureMs: Long = Protocol.MAX_FUTURE_SKEW_MS): Long =
    minOf(modifiedAt, nowMs + maxFutureMs).coerceAtLeast(0L)

/**
 * Stamps local edits. A plain wall clock is not enough: if this device saw a record from another
 * device stamped ahead of its own clock, an edit made right after must still win. So every stamp is
 * at least one past the newest stamp ever observed, which also keeps stamps strictly increasing if
 * the wall clock jumps back.
 */
class RecordClock(
    private val wallClock: () -> Long = System::currentTimeMillis,
    initialFloor: Long = 0L,
) {
    private var floor = initialFloor

    @Synchronized
    fun next(): Long {
        val stamp = maxOf(wallClock(), floor + 1)
        floor = stamp
        return stamp
    }

    /** Call with the modifiedAt of every remote record seen. */
    @Synchronized
    fun observe(remoteModifiedAt: Long) {
        if (remoteModifiedAt > floor) floor = remoteModifiedAt
    }

    @Synchronized
    fun floor(): Long = floor
}
