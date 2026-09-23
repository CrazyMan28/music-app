package com.crazyman28.musicapp.data.localai

import java.io.File

fun InstalledModel.sizeBytes(): Long = File(filePath).length()
