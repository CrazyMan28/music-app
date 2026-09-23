package com.crazyman28.musicapp.util

internal actual fun logError(tag: String, message: String, throwable: Throwable?) {
    System.err.println("$tag: $message")
    throwable?.printStackTrace()
}
