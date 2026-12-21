package com.crazyman28.musicapp.playback

import android.content.Context
import androidx.media3.common.AudioAttributes
import androidx.media3.common.C
import androidx.media3.common.Player
import androidx.media3.exoplayer.ExoPlayer

/** Builds the app's one ExoPlayer; separate from [MusicPlaybackService] so its setup is testable. */
fun buildMusicPlayer(context: Context): ExoPlayer = ExoPlayer.Builder(context)
    // Taking audio focus is what makes us pause when another app starts playing (YouTube Music,
    // a video, a call) and lower our volume for navigation prompts, like every music app. Without
    // it both apps played over each other.
    .setAudioAttributes(
        AudioAttributes.Builder()
            .setUsage(C.USAGE_MEDIA)
            .setContentType(C.AUDIO_CONTENT_TYPE_MUSIC)
            .build(),
        /* handleAudioFocus = */ true,
    )
    .setHandleAudioBecomingNoisy(true)
    .build()
    .apply {
        // Repeat is driven by MediaController; keep a stable default so SESSION reconnects
        // never inherit a stale mode from a previous process lifetime.
        repeatMode = Player.REPEAT_MODE_OFF
    }
