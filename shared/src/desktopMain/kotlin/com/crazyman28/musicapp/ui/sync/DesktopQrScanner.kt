package com.crazyman28.musicapp.ui.sync

import androidx.compose.runtime.Composable

/** Computers pair by pasting the link the host shows; there is no scanner. */
@Composable
actual fun rememberQrScanner(onScanned: (String) -> Unit, onFailed: (String) -> Unit): QrScanLauncher? = null
