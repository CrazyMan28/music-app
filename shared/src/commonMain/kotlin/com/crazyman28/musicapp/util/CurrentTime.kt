package com.crazyman28.musicapp.util

expect fun currentTimeMillis(): Long

/** "YYYY-MM-DD" for the current date, for suggested backup filenames. */
expect fun todayDateString(): String
