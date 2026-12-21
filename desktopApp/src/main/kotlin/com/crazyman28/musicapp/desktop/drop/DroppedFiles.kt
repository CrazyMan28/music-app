package com.crazyman28.musicapp.desktop.drop

import java.awt.datatransfer.DataFlavor
import java.awt.datatransfer.Transferable
import java.io.File
import java.net.URI

/** Gets the dropped files out of a drag, however the OS packaged them. */
object DroppedFiles {
    /**
     * Linux file managers (Nautilus, Dolphin, Thunar) often offer only `text/uri-list`, not Java's
     * file list; Windows Explorer always offers the file list.
     */
    private val URI_LIST: DataFlavor = DataFlavor("text/uri-list;class=java.lang.String")

    fun canImport(transferable: Transferable): Boolean =
        transferable.isDataFlavorSupported(DataFlavor.javaFileListFlavor) || transferable.isDataFlavorSupported(URI_LIST)

    fun files(transferable: Transferable): List<File> = runCatching {
        if (transferable.isDataFlavorSupported(DataFlavor.javaFileListFlavor)) {
            (transferable.getTransferData(DataFlavor.javaFileListFlavor) as List<*>).filterIsInstance<File>()
        } else {
            parseUriList(transferable.getTransferData(URI_LIST) as String)
        }
    }.getOrDefault(emptyList())

    /** RFC 2483 uri-list: one URI per line, `#` comments; only `file:` URIs are files we can read. */
    fun parseUriList(text: String): List<File> = text.lineSequence()
        .map { it.trim() }
        .filter { it.isNotEmpty() && !it.startsWith("#") && it.startsWith("file:", ignoreCase = true) }
        .mapNotNull { line -> runCatching { File(URI(line)) }.getOrNull() }
        .toList()
}
