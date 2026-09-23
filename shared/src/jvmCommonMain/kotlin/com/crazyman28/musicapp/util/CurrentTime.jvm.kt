package com.crazyman28.musicapp.util

actual fun currentTimeMillis(): Long = System.currentTimeMillis()

actual fun todayDateString(): String = java.time.LocalDate.now().toString()
