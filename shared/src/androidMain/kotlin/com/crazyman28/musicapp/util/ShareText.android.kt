package com.crazyman28.musicapp.util

import android.content.Context
import android.content.Intent

/** Set once from MusicApp.onCreate(); Application context is safe to hold long-term. */
object AppContextHolder {
    lateinit var context: Context
}

actual fun shareText(text: String) {
    val context = AppContextHolder.context
    val intent = Intent(Intent.ACTION_SEND).setType("text/plain").putExtra(Intent.EXTRA_TEXT, text)
    val chooser = Intent.createChooser(intent, "Share song").addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)
    context.startActivity(chooser)
}
