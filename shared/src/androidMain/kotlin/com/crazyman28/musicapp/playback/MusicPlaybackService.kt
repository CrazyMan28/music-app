package com.crazyman28.musicapp.playback

import android.content.Context
import android.util.Log
import androidx.media3.common.AudioAttributes
import androidx.media3.common.C
import androidx.media3.common.Player
import androidx.media3.exoplayer.ExoPlayer
import androidx.media3.session.MediaSession
import androidx.media3.session.MediaSessionService
import com.crazyman28.musicapp.data.repository.PlaylistRepository
import com.crazyman28.musicapp.data.settings.KeyValueStore
import com.google.common.util.concurrent.ListenableFuture
import com.google.common.util.concurrent.SettableFuture
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import kotlinx.coroutines.launch
import org.koin.core.context.GlobalContext

class MusicPlaybackService : MediaSessionService() {

    private var player: ExoPlayer? = null
    private var mediaSession: MediaSession? = null
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.IO)

    override fun onCreate() {
        super.onCreate()
        val exoPlayer = createPlayer(this)
        player = exoPlayer
        mediaSession = MediaSession.Builder(this, exoPlayer).setCallback(ResumptionCallback()).build()
    }

    /**
     * After Android killed the app, a play press on headphones, in the car or on the lock screen's
     * resume card starts this service through MediaButtonReceiver and asks for what to play: the
     * queue and position saved by [ResumeTracker].
     */
    private inner class ResumptionCallback : MediaSession.Callback {
        override fun onPlaybackResumption(
            mediaSession: MediaSession,
            controller: MediaSession.ControllerInfo,
        ): ListenableFuture<MediaSession.MediaItemsWithStartPosition> {
            val result = SettableFuture.create<MediaSession.MediaItemsWithStartPosition>()
            scope.launch {
                try {
                    val koin = GlobalContext.getOrNull() ?: error("the app isn't initialised")
                    val point = PlaybackResumeStore(koin.get<KeyValueStore>()).load()
                    val items = PlaybackResumption.items(point, koin.get<PlaylistRepository>().allSongsOnce())
                        ?: error("nothing to resume")
                    result.set(items)
                } catch (e: Exception) {
                    Log.i(TAG, "No playback to resume: ${e.message}")
                    result.setException(e)
                }
            }
            return result
        }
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
        scope.cancel()
        mediaSession?.run {
            player?.release()
            release()
            mediaSession = null
        }
        player = null
        super.onDestroy()
    }

    companion object {
        private const val TAG = "MusicPlaybackService"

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
