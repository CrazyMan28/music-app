package com.crazyman28.musicapp.playback

import com.crazyman28.musicapp.util.OsFamily
import java.io.File
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFailsWith
import kotlin.test.assertFalse
import kotlin.test.assertTrue

class DesktopPlaybackSupportTest {
    @Test
    fun `file URI is converted to a playable absolute path`() {
        val file = File.createTempFile("music-app-playback", ".m4a")
        try {
            assertEquals(
                file.absolutePath,
                DesktopPlaybackSupport.resolveMediaMrl(file.toURI().toString()).getOrThrow(),
            )
        } finally {
            file.delete()
        }
    }

    @Test
    fun `missing local file is rejected before native playback`() {
        val missing = File.createTempFile("music-app-missing", ".m4a").apply { delete() }

        assertFailsWith<IllegalStateException> {
            DesktopPlaybackSupport.resolveMediaMrl(missing.toURI().toString()).getOrThrow()
        }
    }

    @Test
    fun `factory arguments include plugin path for bundled VLC`() {
        val bundled = File.createTempFile("music-app-vlc", "dir").apply {
            delete()
            mkdirs()
        }
        val plugins = File(bundled, "plugins").apply { mkdirs() }
        try {
            val args = DesktopPlaybackSupport.factoryArguments(bundled)
            assertTrue(args.any { it == "--plugin-path=${plugins.absolutePath}" })
            assertTrue(args.contains("--intf=dummy"))
        } finally {
            plugins.delete()
            bundled.delete()
        }
    }

    @Test
    fun `linux recognises versioned libvlc shared objects but windows does not`() {
        val dir = java.nio.file.Files.createTempDirectory("music-app-vlc-linux").toFile()
        try {
            File(dir, "libvlc.so.5").writeText("")
            File(dir, "libvlccore.so.9").writeText("")

            assertTrue(DesktopPlaybackSupport.hasVlcLibraries(dir, OsFamily.LINUX))
            assertFalse(DesktopPlaybackSupport.hasVlcLibraries(dir, OsFamily.WINDOWS))
        } finally {
            dir.deleteRecursively()
        }
    }

    @Test
    fun `windows needs both dlls and linux needs both libraries`() {
        val dir = java.nio.file.Files.createTempDirectory("music-app-vlc-partial").toFile()
        try {
            File(dir, "libvlc.dll").writeText("")
            assertFalse(DesktopPlaybackSupport.hasVlcLibraries(dir, OsFamily.WINDOWS), "libvlccore.dll missing")
            File(dir, "libvlccore.dll").writeText("")
            assertTrue(DesktopPlaybackSupport.hasVlcLibraries(dir, OsFamily.WINDOWS))

            File(dir, "libvlc.so").writeText("")
            assertFalse(DesktopPlaybackSupport.hasVlcLibraries(dir, OsFamily.LINUX), "libvlccore.so missing")
        } finally {
            dir.deleteRecursively()
        }
    }

    @Test
    fun `a missing directory has no vlc libraries`() {
        assertFalse(DesktopPlaybackSupport.hasVlcLibraries(File("/definitely/not/here"), OsFamily.LINUX))
    }

    @Test
    fun `linux asks the user to install vlc while windows keeps its reinstall hint`() {
        val linux = DesktopPlaybackSupport.unavailableMessage(OsFamily.LINUX, initializationFailed = true)
        assertTrue("sudo apt install vlc" in linux, linux)

        assertTrue(
            "Reinstall" in DesktopPlaybackSupport.unavailableMessage(OsFamily.WINDOWS, initializationFailed = false),
        )
        assertTrue(
            "could not start" in DesktopPlaybackSupport.unavailableMessage(OsFamily.WINDOWS, initializationFailed = true),
        )
    }

    @Test
    fun `factory arguments omit plugin path when plugins folder is missing`() {
        val bundled = File.createTempFile("music-app-vlc-empty", "dir").apply {
            delete()
            mkdirs()
        }
        try {
            val args = DesktopPlaybackSupport.factoryArguments(bundled)
            assertTrue(args.none { it.startsWith("--plugin-path=") })
        } finally {
            bundled.delete()
        }
    }
}
