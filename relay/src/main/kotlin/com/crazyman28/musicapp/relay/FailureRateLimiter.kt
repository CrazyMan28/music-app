package com.crazyman28.musicapp.relay

/**
 * Counts failures per key (a client address) in a sliding window. Used on pairing: the codes are
 * 128 bits, so guessing is hopeless, but there is no reason to let anyone hammer the endpoint.
 * Only failures count; a successful pairing never locks anyone out.
 */
class FailureRateLimiter(
    private val maxFailures: Int = 10,
    private val windowMs: Long = 5 * 60 * 1000L,
    private val now: () -> Long = System::currentTimeMillis,
) {
    private val failures = HashMap<String, ArrayDeque<Long>>()

    @Synchronized
    fun isLimited(key: String): Boolean = recentFailures(key)?.let { it.size >= maxFailures } ?: false

    @Synchronized
    fun recordFailure(key: String) {
        if (failures.size >= SWEEP_THRESHOLD) sweep()
        failures.getOrPut(key) { ArrayDeque() }.addLast(now())
    }

    /** Seconds until the limit lifts: when enough old failures have left the window. */
    @Synchronized
    fun retryAfterSeconds(key: String): Long {
        val recent = recentFailures(key) ?: return 0
        if (recent.size < maxFailures) return 0
        // The limit lifts when the failure that makes the count reach the maximum ages out.
        val deciding = recent[recent.size - maxFailures]
        return ((deciding + windowMs - now()) / 1000 + 1).coerceAtLeast(1)
    }

    /** The failures for [key] still inside the window, or null if there are none (the key is forgotten). */
    private fun recentFailures(key: String): ArrayDeque<Long>? {
        val queue = failures[key] ?: return null
        val cutoff = now() - windowMs
        while (queue.isNotEmpty() && queue.first() <= cutoff) queue.removeFirst()
        if (queue.isEmpty()) {
            failures.remove(key)
            return null
        }
        return queue
    }

    /** Many different addresses failing once each must not grow the map without bound. */
    private fun sweep() {
        failures.keys.toList().forEach { recentFailures(it) }
    }

    private companion object {
        const val SWEEP_THRESHOLD = 1_000
    }
}
