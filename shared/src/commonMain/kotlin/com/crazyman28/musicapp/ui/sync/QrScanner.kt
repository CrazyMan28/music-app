package com.crazyman28.musicapp.ui.sync

import androidx.compose.runtime.Composable

fun interface QrScanLauncher {
    /** Opens the scanner; the result arrives through the callbacks given to [rememberQrScanner]. */
    fun launch()
}

/**
 * A QR scanner, or null where there is no way to scan (desktop computers: pairing there is by pasting
 * the link). On Android it opens Google's code scanner, which needs no camera permission. A user who
 * backs out gets no callback at all; [onFailed] receives a message written for the user.
 */
@Composable
expect fun rememberQrScanner(onScanned: (String) -> Unit, onFailed: (String) -> Unit): QrScanLauncher?
