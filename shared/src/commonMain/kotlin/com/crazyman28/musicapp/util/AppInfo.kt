package com.crazyman28.musicapp.util

expect fun appVersionName(): String

/** Bytes used by downloaded songs on disk. */
expect fun downloadsStorageBytes(): Long
