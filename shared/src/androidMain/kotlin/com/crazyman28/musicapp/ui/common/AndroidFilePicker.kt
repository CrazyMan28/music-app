package com.crazyman28.musicapp.ui.common

import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.runtime.Composable
import androidx.compose.ui.platform.LocalContext
import com.crazyman28.musicapp.util.PlatformFileRef
import com.crazyman28.musicapp.util.toFileRef

@Composable
actual fun rememberOpenDocumentPicker(onPicked: (PlatformFileRef?) -> Unit): FileOpenLauncher {
    val context = LocalContext.current
    val launcher = rememberLauncherForActivityResult(ActivityResultContracts.OpenDocument()) { uri ->
        onPicked(uri?.toFileRef(context))
    }
    return FileOpenLauncher { mimeTypes -> launcher.launch(mimeTypes.toTypedArray()) }
}

@Composable
actual fun rememberCreateDocumentPicker(onPicked: (PlatformFileRef?) -> Unit): FileSaveLauncher {
    val context = LocalContext.current
    val launcher = rememberLauncherForActivityResult(ActivityResultContracts.CreateDocument("application/json")) { uri ->
        onPicked(uri?.toFileRef(context))
    }
    return FileSaveLauncher { suggestedName -> launcher.launch(suggestedName) }
}
