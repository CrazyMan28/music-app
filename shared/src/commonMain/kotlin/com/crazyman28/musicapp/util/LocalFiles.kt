package com.crazyman28.musicapp.util

/** Deletes the file a "file:..." URI string points to (songs store File.toURI() strings). */
expect fun deleteLocalFile(uriString: String)
