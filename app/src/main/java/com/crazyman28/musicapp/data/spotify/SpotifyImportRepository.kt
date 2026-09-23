package com.crazyman28.musicapp.data.spotify

import android.content.Context
import android.net.Uri
import android.provider.OpenableColumns
import androidx.work.ExistingWorkPolicy
import androidx.work.OneTimeWorkRequestBuilder
import androidx.work.WorkInfo
import androidx.work.WorkManager
import androidx.work.workDataOf
import com.crazyman28.musicapp.data.download.DownloadTags
import dagger.hilt.android.qualifiers.ApplicationContext
import java.io.File
import javax.inject.Inject
import javax.inject.Singleton
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.withContext
import kotlinx.serialization.builtins.ListSerializer
import kotlinx.serialization.json.Json

sealed interface ImportStartResult {
    data class Started(val playlistCount: Int, val trackCount: Int) : ImportStartResult
    data class Failed(val message: String) : ImportStartResult
}

@Singleton
class SpotifyImportRepository @Inject constructor(
    @ApplicationContext private val context: Context,
) {
    private val workManager = WorkManager.getInstance(context)

    /** Reads and parses the picked file, then hands the track list to [SpotifyImportWorker]. */
    suspend fun startImport(uri: Uri): ImportStartResult = withContext(Dispatchers.IO) {
        val bytes = try {
            val size = context.contentResolver.query(uri, arrayOf(OpenableColumns.SIZE), null, null, null)
                ?.use { c -> if (c.moveToFirst() && !c.isNull(0)) c.getLong(0) else null }
            if (size != null && size > MAX_FILE_BYTES) {
                return@withContext ImportStartResult.Failed("That file is too big (over 50 MB).")
            }
            context.contentResolver.openInputStream(uri)?.use { it.readBytes() }
        } catch (t: Throwable) {
            null
        } ?: return@withContext ImportStartResult.Failed("Couldn't open that file.")

        val playlists = try {
            SpotifyImportParser.parse(displayName(uri), bytes)
        } catch (t: Throwable) {
            emptyList()
        }
        if (playlists.isEmpty()) {
            return@withContext ImportStartResult.Failed(
                "No songs found in that file. Upload the ZIP from Spotify's \"Download your data\" " +
                    "email, or a playlist CSV.",
            )
        }

        // Worker input is capped at 10 KB, so the track list goes through a file.
        val dir = File(context.filesDir, "spotify_import").apply { mkdirs() }
        val file = File(dir, "import_${System.currentTimeMillis()}.json")
        file.writeText(Json.encodeToString(ListSerializer(ImportedPlaylist.serializer()), playlists))

        val request = OneTimeWorkRequestBuilder<SpotifyImportWorker>()
            .setInputData(workDataOf(SpotifyImportWorker.KEY_FILE_PATH to file.absolutePath))
            .addTag(IMPORT_TAG)
            .addTag(DownloadTags.enqueuedAtTag(System.currentTimeMillis()))
            .build()
        // A second upload while one is running waits its turn instead of being dropped.
        workManager.enqueueUniqueWork(UNIQUE_WORK_NAME, ExistingWorkPolicy.APPEND_OR_REPLACE, request)

        ImportStartResult.Started(playlistCount = playlists.size, trackCount = playlists.sumOf { it.tracks.size })
    }

    fun observeImports(): Flow<List<WorkInfo>> = workManager.getWorkInfosByTagFlow(IMPORT_TAG)

    private fun displayName(uri: Uri): String =
        runCatching {
            context.contentResolver.query(uri, arrayOf(OpenableColumns.DISPLAY_NAME), null, null, null)
                ?.use { c -> if (c.moveToFirst()) c.getString(0) else null }
        }.getOrNull() ?: uri.lastPathSegment.orEmpty()

    private companion object {
        const val UNIQUE_WORK_NAME = "spotify_import"
        const val IMPORT_TAG = "spotify_import"
        const val MAX_FILE_BYTES = 50L * 1024 * 1024
    }
}
