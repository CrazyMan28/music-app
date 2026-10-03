package com.crazyman28.musicapp.ui.sync

import androidx.compose.foundation.Canvas
import androidx.compose.foundation.layout.aspectRatio
import androidx.compose.runtime.Composable
import androidx.compose.ui.Modifier
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import kotlin.math.floor

private const val QUIET_ZONE_MODULES = 4

/**
 * Draws a QR code as black modules on white, whatever the app theme: scanners need that contrast and
 * a quiet zone of four modules around the code, so both are fixed here rather than themed.
 * [isDark] reports whether the module at (x, y) of the [size] x [size] grid is dark.
 */
@Composable
fun QrCodeImage(
    size: Int,
    isDark: (x: Int, y: Int) -> Boolean,
    contentDescription: String,
    modifier: Modifier = Modifier,
) {
    Canvas(modifier.aspectRatio(1f).semantics { this.contentDescription = contentDescription }) {
        val total = size + 2 * QUIET_ZONE_MODULES
        // Whole pixels per module keep the edges crisp, which matters more to a scanner than filling every pixel.
        val cell = (this.size.minDimension / total).toInt().coerceAtLeast(1).toFloat()
        val used = cell * total
        // Start on a whole pixel too: a half-pixel offset smears every module edge across two pixels.
        val origin = Offset(floor((this.size.width - used) / 2f), floor((this.size.height - used) / 2f))
        drawRect(Color.White, topLeft = origin, size = Size(used, used))
        for (y in 0 until size) {
            for (x in 0 until size) {
                if (isDark(x, y)) {
                    drawRect(
                        Color.Black,
                        topLeft = Offset(origin.x + (x + QUIET_ZONE_MODULES) * cell, origin.y + (y + QUIET_ZONE_MODULES) * cell),
                        size = Size(cell, cell),
                    )
                }
            }
        }
    }
}
