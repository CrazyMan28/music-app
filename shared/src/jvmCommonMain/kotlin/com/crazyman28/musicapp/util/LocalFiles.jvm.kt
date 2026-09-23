package com.crazyman28.musicapp.util

import java.io.File
import java.net.URI

actual fun deleteLocalFile(uriString: String) {
    File(URI(uriString)).delete()
}
