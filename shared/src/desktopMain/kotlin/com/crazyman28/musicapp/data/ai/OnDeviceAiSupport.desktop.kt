package com.crazyman28.musicapp.data.ai

/** Windows and Linux run GGUF models in-process with llama.cpp (see DesktopOnDeviceAiEngine). */
actual fun onDeviceAiSupported(): Boolean = true
