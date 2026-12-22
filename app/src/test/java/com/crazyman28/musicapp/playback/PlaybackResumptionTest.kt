package com.crazyman28.musicapp.playback

import android.app.Application
import android.content.Context
import android.content.Intent
import androidx.test.core.app.ApplicationProvider
import com.crazyman28.musicapp.data.db.SongEntity
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner
import org.robolectric.annotation.Config

/**
 * After Android killed the app, the play button on headphones, the car or the lock screen's "resume"
 * card must start the last queue again, like Spotify does.
 */
@RunWith(RobolectricTestRunner::class)
@Config(sdk = [35], application = Application::class)
class PlaybackResumptionTest {
    private val context: Context = ApplicationProvider.getApplicationContext()

    private fun song(id: Long) = SongEntity(
        id = id, title = "Song $id", artist = "Artist $id", sourceVideoId = "v$id", localUri = "file:///music/s$id.m4a",
        durationMs = 200_000L, addedAt = 0L, thumbnailUrl = "https://i.ytimg.com/vi/v$id/hq.jpg", sourceFormat = "m4a",
    )

    @Test
    fun aHeadsetPlayButtonReachesTheAppEvenWhenItIsNotRunning() {
        val receivers = context.packageManager.queryBroadcastReceivers(
            Intent(Intent.ACTION_MEDIA_BUTTON).setPackage(context.packageName),
            0,
        )
        assertTrue("no MEDIA_BUTTON receiver: Android has nowhere to send the button once the app is gone", receivers.isNotEmpty())
    }

    @Test
    fun theLastQueueIsWhatResumes() {
        val items = PlaybackResumption.items(ResumePoint(listOf(2L, 1L), index = 1, positionMs = 42_000L), listOf(song(1), song(2)))!!
        assertEquals(listOf("2", "1"), items.mediaItems.map { it.mediaId })
        assertEquals(1, items.startIndex)
        assertEquals(42_000L, items.startPositionMs)
        val meta = items.mediaItems[1].mediaMetadata
        assertEquals("Song 1", meta.title.toString())
        assertEquals("Artist 1", meta.artist.toString())
        assertEquals("https://i.ytimg.com/vi/v1/hq.jpg", meta.artworkUri.toString())
    }

    @Test
    fun nothingSavedIsNothingToResume() {
        assertNull(PlaybackResumption.items(null, listOf(song(1))))
        assertNull(PlaybackResumption.items(ResumePoint(listOf(9L), 0, 0L), listOf(song(1))))
    }
}
