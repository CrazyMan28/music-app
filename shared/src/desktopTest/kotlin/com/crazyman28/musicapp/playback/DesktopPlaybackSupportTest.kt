package com.crazyman28.musicapp.playback

import java.io.File
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFailsWith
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
