package com.crazyman28.musicapp.sync.protocol

import com.google.zxing.BinaryBitmap
import com.google.zxing.RGBLuminanceSource
import com.google.zxing.common.HybridBinarizer
import com.google.zxing.qrcode.QRCodeReader
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFailsWith
import kotlin.test.assertTrue

class QrCodeTest {
    /** Draws the matrix the way a screen would (scaled, with a quiet zone) and scans it back. */
    private fun scan(matrix: QrMatrix, scale: Int = 6, quietZone: Int = 4): String {
        val modules = matrix.size + 2 * quietZone
        val side = modules * scale
        val pixels = IntArray(side * side) { index ->
            val x = index % side / scale - quietZone
            val y = index / side / scale - quietZone
            if (matrix.isDark(x, y)) 0xFF000000.toInt() else 0xFFFFFFFF.toInt()
        }
        val bitmap = BinaryBitmap(HybridBinarizer(RGBLuminanceSource(side, side, pixels)))
        return QRCodeReader().decode(bitmap).text
    }

    @Test
    fun `a real pairing link scans back to exactly the same text`() {
        val link = PairingLink(
            hubId = "3f2b6b2e-6c1a-4e7a-9c3a-2a1e6f7d9b10",
            fingerprint = "A".repeat(43),
            token = "tok_" + "x".repeat(24),
            addresses = listOf(
                HubAddress("192.168.1.20", 8443),
                HubAddress("100.101.102.103", 8443),
                HubAddress("pc.tail1234.ts.net", 8443),
                HubAddress("fd7a:115c:a1e0::1", 8443),
            ),
            name = "Living-room PC",
            kind = HubKind.PC,
        ).encode()

        assertEquals(link, scan(QrCode.encode(link)))
        assertEquals(link, PairingLink.parse(scan(QrCode.encode(link))).encode())
    }

    @Test
    fun `unicode text survives`() {
        assertEquals("Zoë 🎵", scan(QrCode.encode("Zoë 🎵")))
    }

    @Test
    fun `the matrix is square with no built in quiet zone`() {
        val matrix = QrCode.encode("hello")

        // Version 1 is 21 modules wide; a finder pattern's dark corner sits at the very edge.
        assertEquals(21, matrix.size)
        assertTrue(matrix[0, 0])
        assertTrue(matrix[matrix.size - 1, 0])
        assertTrue(matrix[0, matrix.size - 1])
    }

    @Test
    fun `reading outside the matrix is light`() {
        val matrix = QrCode.encode("hello")

        assertEquals(false, matrix.isDark(-1, 0))
        assertEquals(false, matrix.isDark(0, matrix.size))
    }

    @Test
    fun `terminal rendering uses two module rows per line and explicit colours`() {
        val matrix = QrCode.encode("hello")
        val lines = matrix.toTerminalString(quietZone = 2).lines()

        assertEquals((matrix.size + 4 + 1) / 2, lines.size)
        assertTrue(lines.all { it.startsWith("\u001B[47;30m") && it.endsWith("\u001B[0m") })
        assertTrue(lines.any { '█' in it })
    }

    @Test
    fun `a matrix must match its declared size`() {
        assertFailsWith<IllegalArgumentException> { QrMatrix(3, BooleanArray(8)) }
    }
}
