package com.crazyman28.musicapp.playback

import android.app.Application
import android.media.AudioManager
import android.os.Looper
import androidx.media3.common.C
import androidx.media3.common.MediaItem
import androidx.test.core.app.ApplicationProvider
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNotNull
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner
import org.robolectric.Shadows.shadowOf
import org.robolectric.annotation.Config

/**
 * Android's "another app starts playing, this one pauses" (YouTube Music, a video, a call) only
 * works when the player takes audio focus, which ExoPlayer does only when told to.
 */
@RunWith(RobolectricTestRunner::class)
@Config(sdk = [35], application = Application::class)
class MusicPlayerFactoryTest {

    private val context: Application = ApplicationProvider.getApplicationContext()

    @Test
    fun `playing takes audio focus so another app starting to play pauses us`() {
        val player = buildMusicPlayer(context)
        try {
            player.setMediaItem(MediaItem.fromUri("file:///nonexistent/song.mp3"))
            player.prepare()
            player.play()
            val audioManager = shadowOf(context.getSystemService(AudioManager::class.java))
            // ExoPlayer asks for focus from its own playback thread, so give it a moment.
            val deadline = System.currentTimeMillis() + 5_000
            while (audioManager.lastAudioFocusRequest == null && System.currentTimeMillis() < deadline) {
                shadowOf(Looper.getMainLooper()).idle()
                Thread.sleep(20)
            }
            assertNotNull("the player never asked for audio focus", audioManager.lastAudioFocusRequest)
        } finally {
            player.release()
        }
    }

    @Test
    fun `the player tells Android it plays music`() {
        val player = buildMusicPlayer(context)
        try {
            assertEquals(C.USAGE_MEDIA, player.audioAttributes.usage)
            assertEquals(C.AUDIO_CONTENT_TYPE_MUSIC, player.audioAttributes.contentType)
        } finally {
            player.release()
        }
    }
}
