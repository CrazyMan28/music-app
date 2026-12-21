package com.crazyman28.musicapp.data.localai

import java.io.File
import java.nio.file.Files
import kotlin.test.Test
import kotlin.test.assertEquals

class WindowsRuntimeDllsTest {
    private fun bundle(vararg names: String): File {
        val resources = Files.createTempDirectory("res").toFile()
        val dir = File(resources, "vcruntime").apply { mkdirs() }
        names.forEach { File(dir, it).writeText("dll") }
        return resources
    }

    @Test
    fun loadsTheBundledVisualCRuntimeInDependencyOrderOnWindows() {
        // vcomp140 (OpenMP) is what llama.cpp needs and most PCs lack; the others are its own deps.
        val resources = bundle("vcomp140.dll", "msvcp140.dll", "vcruntime140_1.dll", "vcruntime140.dll")

        val order = WindowsRuntimeDlls.toPreload(resources, osName = "Windows 11").map { it.name }

        assertEquals(listOf("vcruntime140.dll", "vcruntime140_1.dll", "msvcp140.dll", "vcomp140.dll"), order)
    }

    @Test
    fun skipsDllsThatAreNotBundled() {
        val resources = bundle("vcomp140.dll")

        assertEquals(listOf("vcomp140.dll"), WindowsRuntimeDlls.toPreload(resources, "Windows 10").map { it.name })
    }

    @Test
    fun loadsNothingOffWindowsOrWithoutAResourcesFolder() {
        val resources = bundle("vcomp140.dll")

        assertEquals(emptyList(), WindowsRuntimeDlls.toPreload(resources, "Linux"))
        assertEquals(emptyList(), WindowsRuntimeDlls.toPreload(null, "Windows 11"))
    }
}
