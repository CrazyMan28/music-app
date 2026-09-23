package com.crazyman28.musicapp.util

internal actual fun logError(tag: String, message: String, throwable: Throwable?) {
    android.util.Log.e(tag, message, throwable)
}
