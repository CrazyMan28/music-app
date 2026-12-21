package com.crazyman28.musicapp.data.ai

import java.lang.management.ManagementFactory
import kotlin.math.ceil

/** Needs the jdk.management module in the packaged runtime; without it the RAM hint is just left out. */
actual fun totalRamGb(): Int = runCatching {
    val bean = ManagementFactory.getOperatingSystemMXBean() as com.sun.management.OperatingSystemMXBean
    ceil(bean.totalMemorySize / 1_000_000_000.0).toInt()
}.getOrDefault(0)

actual val thisDeviceNoun: String = "computer"
