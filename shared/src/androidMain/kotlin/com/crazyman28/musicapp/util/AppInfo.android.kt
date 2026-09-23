package com.crazyman28.musicapp.util

actual fun appVersionName(): String {
    val context = AppContextHolder.context
    return runCatching { context.packageManager.getPackageInfo(context.packageName, 0).versionName }.getOrNull().orEmpty()
}

actual fun downloadsStorageBytes(): Long {
    val dir = AppContextHolder.context.getExternalFilesDir(null)?.let { java.io.File(it, "music") }
    return dir?.listFiles()?.sumOf { it.length() } ?: 0L
}
