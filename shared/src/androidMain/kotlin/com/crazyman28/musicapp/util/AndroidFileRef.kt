package com.crazyman28.musicapp.util

import android.content.Context
import android.net.Uri
import android.provider.OpenableColumns
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext

class AndroidFileRef(val uri: Uri, override val displayName: String) : PlatformFileRef

fun Uri.toFileRef(context: Context): AndroidFileRef {
    val name = context.contentResolver.query(this, null, null, null, null)?.use { cursor ->
        val idx = cursor.getColumnIndex(OpenableColumns.DISPLAY_NAME)
        if (idx >= 0 && cursor.moveToFirst()) cursor.getString(idx) else null
    } ?: lastPathSegment.orEmpty()
    return AndroidFileRef(this, name)
}

actual suspend fun PlatformFileRef.readBytes(): ByteArray? = withContext(Dispatchers.IO) {
    val uri = (this@readBytes as AndroidFileRef).uri
    runCatching { AppContextHolder.context.contentResolver.openInputStream(uri)?.use { it.readBytes() } }.getOrNull()
}

actual suspend fun PlatformFileRef.writeBytes(bytes: ByteArray): Boolean = withContext(Dispatchers.IO) {
    val uri = (this@writeBytes as AndroidFileRef).uri
    runCatching {
        AppContextHolder.context.contentResolver.openOutputStream(uri, "wt")?.use { it.write(bytes) }
        true
    }.getOrDefault(false)
}
