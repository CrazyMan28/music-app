package com.crazyman28.musicapp.playback

import android.app.Application
import android.content.Context
import android.media.AudioManager
import android.os.Looper
import androidx.media3.common.C
import androidx.media3.common.MediaItem
import androidx.media3.common.util.UnstableApi
import androidx.media3.datasource.TransferListener
import androidx.media3.exoplayer.ExoPlayer
import androidx.media3.exoplayer.source.BaseMediaSource
import androidx.media3.exoplayer.source.MediaPeriod
import androidx.media3.exoplayer.source.MediaSource
import androidx.media3.exoplayer.upstream.Allocator
import androidx.test.core.app.ApplicationProvider
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertTrue
import org.junit.Before
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner
import org.robolectric.Shadows.shadowOf
import org.robolectric.annotation.Config

/**
 * The phone player has to behave like other music apps: it holds audio focus while playing, so it
 * pauses when another app (YouTube Music, a video, a call) starts, and Android routes headphone
 * and Bluetooth play/pause/next/previous buttons to it.
 */
@RunWith(RobolectricTestRunner::class)
@Config(sdk = [35], application = Application::class)
class MusicPlayerAudioFocusTest {
    private val context: Context = ApplicationProvider.getApplicationContext()
    private val audioManager = context.getSystemService(Context.AUDIO_SERVICE) as AudioManager
    private lateinit var player: ExoPlayer

    @Before
    fun setUp() {
        player = MusicPlaybackService.createPlayer(context)
    }

    @After
    fun tearDown() {
        player.release()
        shadowOf(Looper.getMainLooper()).idle()
    }

    @Test
    fun playerIsConfiguredAsMusic() {
        assertEquals(C.USAGE_MEDIA, player.audioAttributes.usage)
        assertEquals(C.AUDIO_CONTENT_TYPE_MUSIC, player.audioAttributes.contentType)
    }

    @Test
    fun playingRequestsAudioFocus() {
        startPlaying()

        val request = shadowOf(audioManager).lastAudioFocusRequest
        assertNotNull("pressing play must request audio focus", request)
        assertEquals(AudioManager.AUDIOFOCUS_GAIN, request!!.durationHint)
    }

    @Test
    fun pausesWhenAnotherAppStartsPlaying() {
        startPlaying()
        assertTrue(player.playWhenReady)

        anotherAppTakesAudioFocus(AudioManager.AUDIOFOCUS_LOSS)

        assertFalse("another app took over the audio, so we must pause", player.playWhenReady)
    }

    @Test
    fun pausesForAShortInterruptionAndResumesAfterIt() {
        startPlaying()

        anotherAppTakesAudioFocus(AudioManager.AUDIOFOCUS_LOSS_TRANSIENT)
        assertFalse("must not play over a short interruption", player.isPlaying)
        assertTrue("still meant to play once the interruption ends", player.playWhenReady)

        anotherAppTakesAudioFocus(AudioManager.AUDIOFOCUS_GAIN)
        assertTrue(player.playWhenReady)
    }

    @Test
    fun pausesWhenHeadphonesAreUnpluggedOrBluetoothDisconnects() {
        startPlaying()
        assertTrue(player.playWhenReady)

        context.sendBroadcast(android.content.Intent(AudioManager.ACTION_AUDIO_BECOMING_NOISY))
        settle()

        assertFalse("the music must not suddenly come out of the phone speaker", player.playWhenReady)
    }

    @Test
    fun keepsPlayingQuieterUnderANotificationSound() {
        startPlaying()

        anotherAppTakesAudioFocus(AudioManager.AUDIOFOCUS_LOSS_TRANSIENT_CAN_DUCK)

        assertTrue("a notification ducks the music, it doesn't pause it", player.playWhenReady)
    }

    /** Starts playback of a track that stays buffering, like a stream that is still loading. */
    @OptIn(UnstableApi::class)
    private fun startPlaying() {
        player.setMediaSource(NeverLoadingSource())
        player.prepare()
        player.play()
        settle()
    }

    private fun anotherAppTakesAudioFocus(change: Int) {
        val request = shadowOf(audioManager).lastAudioFocusRequest
        assertNotNull("the player never asked for audio focus, so Android can't tell it to pause", request)
        request!!.listener.onAudioFocusChange(change)
        settle()
    }

    /** Media3 handles audio focus on its playback thread, then reports back on the main looper. */
    private fun settle() {
        repeat(20) {
            Thread.sleep(10)
            shadowOf(Looper.getMainLooper()).idle()
        }
    }

    @OptIn(UnstableApi::class)
    private class NeverLoadingSource : BaseMediaSource() {
        override fun getMediaItem(): MediaItem = MediaItem.fromUri("https://example.invalid/song.mp3")

        override fun prepareSourceInternal(mediaTransferListener: TransferListener?) = Unit

        override fun maybeThrowSourceInfoRefreshError() = Unit

        override fun createPeriod(id: MediaSource.MediaPeriodId, allocator: Allocator, startPositionUs: Long): MediaPeriod =
            throw UnsupportedOperationException("never loads")

        override fun releasePeriod(mediaPeriod: MediaPeriod) = Unit

        override fun releaseSourceInternal() = Unit
    }
}
