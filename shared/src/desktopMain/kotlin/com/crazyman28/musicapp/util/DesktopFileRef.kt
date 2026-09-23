package com.crazyman28.musicapp.util

import java.io.File

class DesktopFileRef(val file: File) : PlatformFileRef {
    override val displayName: String get() = file.name
}

actual suspend fun PlatformFileRef.readBytes(): ByteArray? =
    runCatching { (this as DesktopFileRef).file.readBytes() }.getOrNull()

actual suspend fun PlatformFileRef.writeBytes(bytes: ByteArray): Boolean =
    runCatching { (this as DesktopFileRef).file.writeBytes(bytes); true }.getOrDefault(false)
