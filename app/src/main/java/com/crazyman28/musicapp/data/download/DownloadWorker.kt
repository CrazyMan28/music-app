package com.crazyman28.musicapp.data.download

import android.app.Notification
import android.content.Context
import android.content.pm.ServiceInfo
import android.os.Build
import android.util.Log
import androidx.hilt.work.HiltWorker
import androidx.work.CoroutineWorker
import androidx.work.ForegroundInfo
import androidx.work.WorkerParameters
import androidx.work.workDataOf
import com.crazyman28.musicapp.data.db.SongDao
import com.crazyman28.musicapp.data.db.SongEntity
import com.crazyman28.musicapp.data.network.AppHttpClient
import com.crazyman28.musicapp.data.newpipe.NewPipeStreamResolver
import com.crazyman28.musicapp.data.newpipe.StreamResolveResult
import com.crazyman28.musicapp.data.repository.PlaylistRepository
import dagger.assisted.Assisted
import dagger.assisted.AssistedInject
import java.io.File
import kotlin.coroutines.cancellation.CancellationException
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import okhttp3.Request

@HiltWorker
class DownloadWorker @AssistedInject constructor(
    @Assisted appContext: Context,
    @Assisted workerParams: WorkerParameters,
    private val streamResolver: NewPipeStreamResolver,
    private val songDao: SongDao,
    private val playlistRepository: PlaylistRepository,
    private val notifications: DownloadNotifications,
) : CoroutineWorker(appContext, workerParams) {

    override suspend fun getForegroundInfo(): ForegroundInfo = buildForegroundInfo(0)

    override suspend fun doWork(): Result = withContext(Dispatchers.IO) {
        val title = inputData.getString(KEY_TITLE)
        val videoId = inputData.getString(KEY_VIDEO_ID) ?: return@withContext Result.failure(
            workDataOf(KEY_TITLE to title, KEY_RESULT_ERROR to "Missing video ID - nothing to download."),
        ).also { Log.e(TAG, "Download of '$title' enqueued without a video ID") }
        val displayTitle = title ?: videoId
        Log.i(TAG, "Starting download of '$displayTitle' ($videoId), attempt ${runAttemptCount + 1}")
        val artist = inputData.getString(KEY_ARTIST).orEmpty()
        val targetPlaylistId = inputData.getLong(KEY_TARGET_PLAYLIST_ID, -1L).takeIf { it >= 0L }
        val thumbnailUrl = inputData.getString(KEY_THUMBNAIL_URL)

        // Wrap everything, not just the byte-copy - any unexpected exception here (Room, NewPipe
        // init, etc.) would otherwise unwind past our Result.failure() calls and CoroutineWorker
        // would report a bare failure with no title/message, which is exactly the "song /
        // Download failed" with no real info users were seeing.
        try {
            // Progress first, so the title is visible even if promoting to foreground fails.
            setProgress(workDataOf(KEY_TITLE to displayTitle, KEY_PROGRESS_PERCENT to 0, KEY_STAGE to STAGE_RESOLVING))
            trySetForeground(0)

            val existing = songDao.findBySourceVideoId(videoId)
            if (existing != null) {
                targetPlaylistId?.let { playlistRepository.addSongToPlaylist(it, existing.id) }
                return@withContext Result.success(workDataOf(KEY_TITLE to displayTitle, KEY_RESULT_SONG_ID to existing.id))
            }

            val resolved = streamResolver.resolveAudioStream(videoId)
            if (resolved is StreamResolveResult.Failed) {
                Log.e(TAG, "Stream resolution failed for $videoId: ${resolved.message}")
                return@withContext Result.failure(
                    workDataOf(KEY_TITLE to displayTitle, KEY_RESULT_ERROR to resolved.message),
                )
            }
            val stream = (resolved as StreamResolveResult.Resolved).stream

            val outputDir = File(applicationContext.getExternalFilesDir(null), "music").apply { mkdirs() }
            val outputFile = File(outputDir, "$videoId.${stream.fileExtension}")

            setProgress(workDataOf(KEY_TITLE to displayTitle, KEY_PROGRESS_PERCENT to 0, KEY_STAGE to STAGE_DOWNLOADING))
            try {
                downloadToFile(stream.url, outputFile) { percent ->
                    trySetForeground(percent)
                    setProgress(workDataOf(KEY_TITLE to displayTitle, KEY_PROGRESS_PERCENT to percent, KEY_STAGE to STAGE_DOWNLOADING))
                }
            } catch (t: Throwable) {
                if (t is CancellationException) throw t
                Log.e(TAG, "Downloading audio for $videoId failed", t)
                outputFile.delete()
                return@withContext Result.failure(
                    workDataOf(KEY_TITLE to displayTitle, KEY_RESULT_ERROR to "Download failed: ${t.describe()}"),
                )
            }

            val songId = songDao.insert(
                SongEntity(
                    title = displayTitle,
                    artist = artist,
                    sourceVideoId = videoId,
                    localUri = outputFile.toURI().toString(),
                    durationMs = 0L,
                    addedAt = System.currentTimeMillis(),
                    thumbnailUrl = thumbnailUrl,
                    sourceFormat = stream.fileExtension,
                ),
            )
            targetPlaylistId?.let { playlistRepository.addSongToPlaylist(it, songId) }

            Log.i(TAG, "Downloaded '$displayTitle' ($videoId) as song $songId")
            Result.success(workDataOf(KEY_TITLE to displayTitle, KEY_RESULT_SONG_ID to songId))
        } catch (t: Throwable) {
            // Cancellation (user/system stopped the work) isn't a failure to report.
            if (t is CancellationException) throw t
            Log.e(TAG, "Download of '$displayTitle' ($videoId) failed", t)
            Result.failure(workDataOf(KEY_TITLE to displayTitle, KEY_RESULT_ERROR to t.describe()))
        }
    }

    /**
     * Foreground promotion only keeps the download alive and shows the notification; if the OS
     * refuses it (e.g. ForegroundServiceStartNotAllowedException when the app is backgrounded on
     * Android 12+), keep downloading instead of failing the whole job.
     */
    private suspend fun trySetForeground(progressPercent: Int) {
        try {
            setForeground(buildForegroundInfo(progressPercent))
        } catch (t: Throwable) {
            if (t is CancellationException) throw t
            Log.w(TAG, "Couldn't run download as foreground work; continuing in background", t)
        }
    }

    private suspend fun downloadToFile(url: String, outputFile: File, onProgress: suspend (Int) -> Unit) {
        val request = Request.Builder().url(url).build()
        AppHttpClient.instance.newCall(request).execute().use { response ->
            if (!response.isSuccessful) {
                error("HTTP ${response.code} downloading audio stream")
            }
            val body = response.body ?: error("Empty response body")
            val total = body.contentLength()
            var written = 0L
            var lastReportedPercent = -1

            body.byteStream().use { input ->
                outputFile.outputStream().use { output ->
                    val buffer = ByteArray(8 * 1024)
                    while (true) {
                        val read = input.read(buffer)
                        if (read == -1) break
                        output.write(buffer, 0, read)
                        written += read
                        if (total > 0) {
                            val percent = ((written * 100) / total).toInt()
                            if (percent != lastReportedPercent) {
                                lastReportedPercent = percent
                                onProgress(percent)
                            }
                        }
                    }
                }
            }
        }
    }

    private fun buildForegroundInfo(progressPercent: Int): ForegroundInfo {
        val notification: Notification = notifications.buildProgressNotification(
            title = inputData.getString(KEY_TITLE) ?: "song",
            progressPercent = progressPercent,
        )
        return if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q) {
            ForegroundInfo(
                DownloadNotifications.NOTIFICATION_ID,
                notification,
                ServiceInfo.FOREGROUND_SERVICE_TYPE_DATA_SYNC,
            )
        } else {
            ForegroundInfo(DownloadNotifications.NOTIFICATION_ID, notification)
        }
    }

    companion object {
        private const val TAG = "DownloadWorker"
        const val KEY_VIDEO_ID = "video_id"
        const val KEY_TITLE = "title"
        const val KEY_ARTIST = "artist"
        const val KEY_TARGET_PLAYLIST_ID = "target_playlist_id"
        const val KEY_THUMBNAIL_URL = "thumbnail_url"
        const val KEY_PROGRESS_PERCENT = "progress_percent"
        const val KEY_RESULT_SONG_ID = "result_song_id"
        const val KEY_RESULT_ERROR = "result_error"
        const val DOWNLOAD_TAG = "song_download"

        // Which phase a running download is in, so the UI can say "Finding audio" vs "Downloading".
        const val KEY_STAGE = "stage"
        const val STAGE_RESOLVING = "resolving"
        const val STAGE_DOWNLOADING = "downloading"
    }
}

/** "IOException: HTTP 403 (caused by ...)" - class name plus the root cause, since wrapped messages are often null. */
internal fun Throwable.describe(): String {
    val base = "${javaClass.simpleName}: ${message ?: "no message"}"
    var root: Throwable = this
    while (root.cause != null && root.cause !== root) root = root.cause!!
    return if (root === this) base else "$base (caused by ${root.javaClass.simpleName}: ${root.message ?: "no message"})"
}
