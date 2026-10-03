package com.crazyman28.musicapp.util

import java.io.File
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertTrue

class AppVersionTest {
    @Test
    fun `desktop version is a semantic version`() {
        assertTrue(Regex("""\d+\.\d+\.\d+""").matches(appVersionName()), "got '${appVersionName()}'")
    }

    @Test
    fun `desktop version comes from appVersion in gradle properties`() {
        // Gradle runs module tests with the module directory as the working directory.
        val properties = generateSequence(File("").absoluteFile) { it.parentFile }
            .map { File(it, "gradle.properties") }
            .first { it.isFile }
        val declared = properties.readLines()
            .firstNotNullOf { line -> line.takeIf { it.startsWith("appVersion=") }?.substringAfter('=')?.trim() }
        assertEquals(declared, appVersionName())
    }
}
