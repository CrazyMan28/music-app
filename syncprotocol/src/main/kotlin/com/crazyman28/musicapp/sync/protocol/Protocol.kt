package com.crazyman28.musicapp.sync.protocol

/** Limits and constants both ends of the sync protocol agree on. */
object Protocol {
    /**
     * What a hub reports in [HubInfo.protocol].
     *
     * 1: the first release. 2: adds the `theme_mode` and `discord_presence` pref records. The wire
     * format is unchanged — records are still opaque to the hub and apps ignore pref keys they don't
     * know — so 1 and 2 talk to each other freely; the number tells a newer app what an older peer
     * can understand.
     */
    const val VERSION = 2

    /** The oldest protocol this build still syncs with. */
    const val MIN_COMPATIBLE_VERSION = 1

    /**
     * The `v=` of a pairing link. It moves only when the link itself changes shape, not with
     * [VERSION]: a 1.x app rejects any link above 1, so tying the two would stop it pairing with a
     * newer hub for no reason.
     */
    const val PAIRING_LINK_VERSION = 1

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

    const val MAX_PAIRING_ADDRESSES = 4
}
