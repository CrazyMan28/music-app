package com.crazyman28.musicapp.data.ai

import android.app.ActivityManager
import com.crazyman28.musicapp.util.AppContextHolder
import kotlin.math.ceil

actual fun totalRamGb(): Int = runCatching {
    val info = ActivityManager.MemoryInfo()
    AppContextHolder.context.getSystemService(ActivityManager::class.java).getMemoryInfo(info)
    // totalMem excludes kernel-reserved memory, so an "8 GB" phone reports ~7.4 GB; round up.
    ceil(info.totalMem / 1_000_000_000.0).toInt()
}.getOrDefault(0)

actual val thisDeviceNoun: String = "phone"
