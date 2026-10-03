package com.crazyman28.musicapp.util

actual fun appVersionName(): String = BuildVersion.NAME

actual fun downloadsStorageBytes(): Long =
    AppPaths.default.musicDir.listFiles()?.sumOf { it.length() } ?: 0L
