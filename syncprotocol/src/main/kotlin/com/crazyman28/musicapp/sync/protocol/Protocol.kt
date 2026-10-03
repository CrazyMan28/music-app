package com.crazyman28.musicapp.sync.protocol

/** Limits and constants both ends of the sync protocol agree on. */
object Protocol {
    const val VERSION = 1

    /** Largest audio file the hub will accept or serve. */
    const val MAX_BLOB_BYTES: Long = 512L * 1024 * 1024

    /** Largest JSON body for a changes push. */
    const val MAX_CHANGES_BODY_BYTES: Long = 5L * 1024 * 1024

    const val MAX_RECORDS_PER_PUSH = 200
    const val MAX_RECORDS_PER_PULL = 500

    /** The hub never trusts a device clock further ahead than this. */
    const val MAX_FUTURE_SKEW_MS: Long = 5L * 60 * 1000

    /** A pairing code stops working after this long. */
    const val PAIRING_TOKEN_TTL_MS: Long = 10L * 60 * 1000

    /** Deleted records are remembered this long so offline devices still learn about the delete. */
    const val TOMBSTONE_RETENTION_MS: Long = 180L * 24 * 60 * 60 * 1000

    const val MAX_PAIRING_ADDRESSES = 4
}
