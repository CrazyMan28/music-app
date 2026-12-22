package com.crazyman28.musicapp.playback

import androidx.media3.session.MediaSession
import com.crazyman28.musicapp.data.db.SongEntity

/** What Android's playback resumption (headset button, car, the "resume" card) starts. */
object PlaybackResumption {
    /** The saved queue as player items, or null when there is nothing to resume. */
    fun items(point: ResumePoint?, library: List<SongEntity>): MediaSession.MediaItemsWithStartPosition? {
        val restored = point?.restore(library) ?: return null
        return MediaSession.MediaItemsWithStartPosition(
            restored.songs.map { it.toMediaItem() },
            restored.index,
            restored.positionMs,
        )
    }
}
