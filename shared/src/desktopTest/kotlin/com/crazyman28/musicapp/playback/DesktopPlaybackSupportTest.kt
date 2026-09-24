package com.crazyman28.musicapp.playback

import java.io.File
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFailsWith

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
}
