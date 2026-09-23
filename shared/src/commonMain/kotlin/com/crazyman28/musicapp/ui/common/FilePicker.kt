package com.crazyman28.musicapp.ui.common

import androidx.compose.runtime.Composable
import com.crazyman28.musicapp.util.PlatformFileRef

fun interface FileOpenLauncher {
    /** Opens the OS "pick a file to read" dialog. [mimeTypes] is an Android-style MIME filter,
     * best-effort on desktop (matched to an extension where practical). */
    fun launch(mimeTypes: List<String>)
}

/** [onPicked] receives null if the user cancelled. */
@Composable
expect fun rememberOpenDocumentPicker(onPicked: (PlatformFileRef?) -> Unit): FileOpenLauncher

fun interface FileSaveLauncher {
    /** Opens the OS "save to a new file" dialog, pre-filled with [suggestedName]. */
    fun launch(suggestedName: String)
}

@Composable
expect fun rememberCreateDocumentPicker(onPicked: (PlatformFileRef?) -> Unit): FileSaveLauncher
