package com.crazyman28.musicapp.util

import java.awt.Toolkit
import java.awt.datatransfer.StringSelection

actual fun shareText(text: String) {
    Toolkit.getDefaultToolkit().systemClipboard.setContents(StringSelection(text), null)
}
