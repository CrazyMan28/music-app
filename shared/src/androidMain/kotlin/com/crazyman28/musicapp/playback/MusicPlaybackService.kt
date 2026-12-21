package com.crazyman28.musicapp.playback

import android.content.Context
import androidx.media3.common.AudioAttributes
import androidx.media3.common.C
import androidx.media3.common.Player
import androidx.media3.exoplayer.ExoPlayer
import androidx.media3.session.MediaSession
import androidx.media3.session.MediaSessionService

class MusicPlaybackService : MediaSessionService() {

    private var player: ExoPlayer? = null
    private var mediaSession: MediaSession? = null

    override fun onCreate() {
        super.onCreate()
        val exoPlayer = createPlayer(this)
        player = exoPlayer
        mediaSession = MediaSession.Builder(this, exoPlayer).build()
    }

    override fun onGetSession(controllerInfo: MediaSession.ControllerInfo): MediaSession? = mediaSession

    override fun onTaskRemoved(rootIntent: android.content.Intent?) {
        val session = mediaSession ?: return
        if (!session.player.playWhenReady || session.player.mediaItemCount == 0) {
            stopSelf()
        }
        super.onTaskRemoved(rootIntent)
    }

    override fun onDestroy() {
        mediaSession?.run {
            player?.release()
            release()
            mediaSession = null
        }
        player = null
        super.onDestroy()
    }

    companion object {
        /** The player behind the media session; separate so tests can check how it is configured. */
        fun createPlayer(context: Context): ExoPlayer = ExoPlayer.Builder(context)
            // handleAudioFocus = true: pause when another app (YouTube Music, a video, a call) starts
            // playing, and resume after a short interruption. Holding audio focus is also how
            // Android decides which app gets headphone and Bluetooth button presses.
            .setAudioAttributes(MUSIC_ATTRIBUTES, true)
            // Keep the CPU and Wi-Fi awake while streaming with the screen off.
            .setWakeMode(C.WAKE_MODE_NETWORK)
            .build()
            .apply {
                // Pause when headphones are unplugged or Bluetooth disconnects.
                setHandleAudioBecomingNoisy(true)
                // Repeat is driven by MediaController; keep a stable default so SESSION reconnects
                // never inherit a stale mode from a previous process lifetime.
                repeatMode = Player.REPEAT_MODE_OFF
            }

        private val MUSIC_ATTRIBUTES: AudioAttributes = AudioAttributes.Builder()
            .setUsage(C.USAGE_MEDIA)
            .setContentType(C.AUDIO_CONTENT_TYPE_MUSIC)
            .build()
    }
}
