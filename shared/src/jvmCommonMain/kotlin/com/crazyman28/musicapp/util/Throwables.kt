package com.crazyman28.musicapp.util

/** "IOException: HTTP 403 (caused by ...)" - class name plus the root cause, since wrapped messages are often null. */
fun Throwable.describe(): String {
    val base = "${javaClass.simpleName}: ${message ?: "no message"}"
    var root: Throwable = this
    while (root.cause != null && root.cause !== root) root = root.cause!!
    return if (root === this) base else "$base (caused by ${root.javaClass.simpleName}: ${root.message ?: "no message"})"
}
