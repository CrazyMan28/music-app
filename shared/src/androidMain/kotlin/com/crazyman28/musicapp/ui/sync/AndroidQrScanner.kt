package com.crazyman28.musicapp.ui.sync

import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.ui.platform.LocalContext
import com.google.mlkit.vision.barcode.common.Barcode
import com.google.mlkit.vision.codescanner.GmsBarcodeScannerOptions
import com.google.mlkit.vision.codescanner.GmsBarcodeScanning

@Composable
actual fun rememberQrScanner(onScanned: (String) -> Unit, onFailed: (String) -> Unit): QrScanLauncher? {
    val context = LocalContext.current
    val scanned by rememberUpdatedState(onScanned)
    val failed by rememberUpdatedState(onFailed)
    return remember(context) {
        QrScanLauncher {
            val options = GmsBarcodeScannerOptions.Builder()
                .setBarcodeFormats(Barcode.FORMAT_QR_CODE)
                .enableAutoZoom()
                .build()
            GmsBarcodeScanning.getClient(context, options)
                .startScan()
                .addOnSuccessListener { barcode ->
                    val text = barcode.rawValue
                    if (text.isNullOrBlank()) failed("That QR code was empty. Show the pairing code on the host again.") else scanned(text)
                }
                // Backing out of the scanner is not an error: no callback.
                .addOnFailureListener {
                    failed("Couldn't open the scanner on this device. Paste the pairing link below instead.")
                }
        }
    }
}
