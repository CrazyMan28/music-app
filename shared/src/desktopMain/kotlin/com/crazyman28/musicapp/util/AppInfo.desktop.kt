package com.crazyman28.musicapp.util

import java.io.File

actual fun appVersionName(): String = BuildVersion.NAME

actual fun downloadsStorageBytes(): Long {
    val dir = File(File(System.getProperty("user.home"), "AppData/Local/MusicApp"), "music")
    return dir.listFiles()?.sumOf { it.length() } ?: 0L
}
