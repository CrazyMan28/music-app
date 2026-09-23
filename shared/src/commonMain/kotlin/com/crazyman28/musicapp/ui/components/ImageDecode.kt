package com.crazyman28.musicapp.ui.components

import androidx.compose.ui.graphics.ImageBitmap

expect fun bytesToImageBitmap(bytes: ByteArray): ImageBitmap?
