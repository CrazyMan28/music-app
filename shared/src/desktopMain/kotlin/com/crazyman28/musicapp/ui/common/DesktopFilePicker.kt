package com.crazyman28.musicapp.ui.common

import androidx.compose.runtime.Composable
import androidx.compose.runtime.rememberCoroutineScope
import com.crazyman28.musicapp.util.DesktopFileRef
import com.crazyman28.musicapp.util.PlatformFileRef
import java.awt.FileDialog
import java.awt.Frame
import java.io.File
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext

@Composable
actual fun rememberOpenDocumentPicker(onPicked: (PlatformFileRef?) -> Unit): FileOpenLauncher {
    val scope = rememberCoroutineScope()
    return FileOpenLauncher {
        scope.launch {
            val file = withContext(Dispatchers.IO) {
                val dialog = FileDialog(null as Frame?, "Open", FileDialog.LOAD)
                dialog.isVisible = true
                dialog.file?.let { File(dialog.directory, it) }
            }
            onPicked(file?.let { DesktopFileRef(it) })
        }
    }
}

@Composable
actual fun rememberCreateDocumentPicker(onPicked: (PlatformFileRef?) -> Unit): FileSaveLauncher {
    val scope = rememberCoroutineScope()
    return FileSaveLauncher { suggestedName ->
        scope.launch {
            val file = withContext(Dispatchers.IO) {
                val dialog = FileDialog(null as Frame?, "Save", FileDialog.SAVE)
                dialog.file = suggestedName
                dialog.isVisible = true
                dialog.file?.let { File(dialog.directory, it) }
            }
            onPicked(file?.let { DesktopFileRef(it) })
        }
    }
}
