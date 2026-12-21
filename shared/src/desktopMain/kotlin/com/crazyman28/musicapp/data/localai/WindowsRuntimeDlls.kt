package com.crazyman28.musicapp.data.localai

import java.io.File

/**
 * llama.cpp's Windows library links against Microsoft's Visual C++ runtime, including the OpenMP
 * one (vcomp140.dll) that most PCs don't have unless some other program installed it. The Windows
 * package bundles those DLLs under `vcruntime/` in the app resources (see the CI workflow); loading
 * them first means Windows finds them already in the process when jllama.dll asks for them, so
 * local AI works without the user installing anything.
 */
object WindowsRuntimeDlls {
    /** Dependency order: each DLL only needs the ones before it. */
    private val LOAD_ORDER = listOf("vcruntime140.dll", "vcruntime140_1.dll", "msvcp140.dll", "vcomp140.dll")

    /** The bundled DLLs to load, in order; empty off Windows or when nothing is bundled. */
    fun toPreload(resourcesDir: File?, osName: String): List<File> {
        if (resourcesDir == null || !osName.startsWith("Windows", ignoreCase = true)) return emptyList()
        val dir = File(resourcesDir, "vcruntime")
        return LOAD_ORDER.map { File(dir, it) }.filter { it.isFile }
    }

    /** Loads them into this process. Best effort: a failure leaves the system's copies (if any) in charge. */
    fun preload() {
        val resources = System.getProperty("compose.application.resources.dir")?.let(::File)
        toPreload(resources, System.getProperty("os.name").orEmpty()).forEach { dll ->
            runCatching { System.load(dll.absolutePath) }
                .onFailure { System.err.println("MusicApp: could not load ${dll.name}: $it") }
        }
    }
}
