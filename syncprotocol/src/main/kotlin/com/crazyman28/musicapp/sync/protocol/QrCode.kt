package com.crazyman28.musicapp.sync.protocol

import com.google.zxing.BarcodeFormat
import com.google.zxing.EncodeHintType
import com.google.zxing.qrcode.QRCodeWriter
import com.google.zxing.qrcode.decoder.ErrorCorrectionLevel

/** A QR code as a square grid of modules; true is a dark module. There is no quiet zone in the grid. */
class QrMatrix(val size: Int, private val modules: BooleanArray) {
    init {
        require(modules.size == size * size) { "Matrix data does not match its size" }
    }

    operator fun get(x: Int, y: Int): Boolean = modules[y * size + x]

    /** Out-of-range reads are light, which is what the quiet zone around the code needs. */
    fun isDark(x: Int, y: Int): Boolean = x in 0 until size && y in 0 until size && this[x, y]

    /**
     * Renders the code with half-block characters, two module rows per text line, always as black on
     * white (explicit ANSI colours) so it scans on light and dark terminals alike.
     */
    fun toTerminalString(quietZone: Int = 2): String {
        val low = -quietZone
        val high = size + quietZone
        val lines = ArrayList<String>()
        var y = low
        while (y < high) {
            val line = StringBuilder("\u001B[47;30m")
            for (x in low until high) {
                val top = isDark(x, y)
                val bottom = isDark(x, y + 1)
                line.append(
                    when {
                        top && bottom -> '█'
                        top -> '▀'
                        bottom -> '▄'
                        else -> ' '
                    },
                )
            }
            line.append("\u001B[0m")
            lines.add(line.toString())
            y += 2
        }
        return lines.joinToString("\n")
    }
}

object QrCode {
    /** Medium error correction: a screen is read at close range, so density matters more than damage tolerance. */
    fun encode(text: String): QrMatrix {
        val hints = mapOf(
            EncodeHintType.ERROR_CORRECTION to ErrorCorrectionLevel.M,
            EncodeHintType.CHARACTER_SET to "UTF-8",
            EncodeHintType.MARGIN to 0,
        )
        val bits = QRCodeWriter().encode(text, BarcodeFormat.QR_CODE, 0, 0, hints)
        val size = bits.width
        val modules = BooleanArray(size * size)
        for (y in 0 until size) for (x in 0 until size) modules[y * size + x] = bits[x, y]
        return QrMatrix(size, modules)
    }
}
