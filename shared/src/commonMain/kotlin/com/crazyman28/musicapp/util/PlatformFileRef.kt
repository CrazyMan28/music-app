package com.crazyman28.musicapp.util

/** A file the user picked (import) or is saving to (export), opaque outside platform code. */
interface PlatformFileRef {
    val displayName: String
}

expect suspend fun PlatformFileRef.readBytes(): ByteArray?
expect suspend fun PlatformFileRef.writeBytes(bytes: ByteArray): Boolean
