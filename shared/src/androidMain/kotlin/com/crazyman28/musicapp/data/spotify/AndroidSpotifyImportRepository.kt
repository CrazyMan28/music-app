package com.crazyman28.musicapp.data.spotify

import android.content.Context
import android.provider.OpenableColumns
import androidx.work.ExistingWorkPolicy
import androidx.work.OneTimeWorkRequestBuilder
import androidx.work.WorkInfo
import androidx.work.WorkManager
import androidx.work.workDataOf
import com.crazyman28.musicapp.data.download.DownloadTags
import com.crazyman28.musicapp.ui.library.ImportStatus
import com.crazyman28.musicapp.ui.library.importDoneMessage
import com.crazyman28.musicapp.util.AndroidFileRef
import com.crazyman28.musicapp.util.PlatformFileRef
import java.io.File
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.combine
import kotlinx.coroutines.withContext
import kotlinx.serialization.builtins.ListSerializer
import kotlinx.serialization.json.Json

class AndroidSpotifyImportRepository(
    private val context: Context,
) : SpotifyImportRepository {
    private val workManager = WorkManager.getInstance(context)

    override suspend fun startImport(fileRef: PlatformFileRef): ImportStartResult = withContext(Dispatchers.IO) {
        val uri = (fileRef as AndroidFileRef).uri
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

        val report = SpotifyImportParser.parseWithReport(fileRef.displayName, bytes)
        val playlists = report.playlists
        if (playlists.isEmpty()) {
            return@withContext ImportStartResult.Failed(
                "No songs found in that file. Upload the my_spotify_data.zip from Spotify's " +
                    "\"Download your data\" email (Account data or Extended streaming history), or a playlist CSV. " +
                    report.describe(),
            )
        }

        val dir = File(context.filesDir, "spotify_import").apply { mkdirs() }
        val file = File(dir, "import_${System.currentTimeMillis()}.json")
        file.writeText(Json.encodeToString(ListSerializer(ImportedPlaylist.serializer()), playlists))

        val request = OneTimeWorkRequestBuilder<SpotifyImportWorker>()
            .setInputData(workDataOf(SpotifyImportWorker.KEY_FILE_PATH to file.absolutePath))
            .addTag(IMPORT_TAG)
            .addTag(DownloadTags.enqueuedAtTag(System.currentTimeMillis()))
            .build()
        workManager.enqueueUniqueWork(UNIQUE_WORK_NAME, ExistingWorkPolicy.APPEND_OR_REPLACE, request)

        ImportStartResult.Started(playlistCount = playlists.size, trackCount = playlists.sumOf { it.tracks.size })
    }

    private fun observeImports(): Flow<List<WorkInfo>> = workManager.getWorkInfosByTagFlow(IMPORT_TAG)

    override fun observeImportStatus(dismissedIds: Flow<Set<String>>): Flow<ImportStatus?> =
        combine(observeImports(), dismissedIds) { workInfos, dismissed -> workInfos.toImportStatus(dismissed) }

    private fun List<WorkInfo>.toImportStatus(dismissedIds: Set<String>): ImportStatus? {
        val visible = filterNot { it.id.toString() in dismissedIds || it.state == WorkInfo.State.CANCELLED }
        val info = visible.firstOrNull { it.state == WorkInfo.State.RUNNING }
            ?: visible.firstOrNull { !it.state.isFinished }
            ?: visible.maxByOrNull { DownloadTags.enqueuedAtFrom(it.tags) ?: 0L }
            ?: return null
        return when (info.state) {
            WorkInfo.State.SUCCEEDED -> {
                val out = info.outputData
                val queued = out.getInt(SpotifyImportWorker.KEY_QUEUED, 0)
                val playlists = out.getInt(SpotifyImportWorker.KEY_PLAYLIST_COUNT, 0)
                val missing = out.getInt(SpotifyImportWorker.KEY_NOT_FOUND_COUNT, 0)
                ImportStatus(
                    id = info.id.toString(),
                    isRunning = false,
                    message = importDoneMessage(queued, playlists, missing),
                    notFound = out.getString(SpotifyImportWorker.KEY_NOT_FOUND).orEmpty()
                        .lines().filter { it.isNotBlank() },
                    isError = false,
                )
            }
            WorkInfo.State.FAILED -> ImportStatus(
                id = info.id.toString(),
                isRunning = false,
                message = info.outputData.getString(SpotifyImportWorker.KEY_ERROR) ?: "Import failed.",
                notFound = emptyList(),
                isError = true,
            )
            else -> {
                val done = info.progress.getInt(SpotifyImportWorker.KEY_DONE, 0)
                val total = info.progress.getInt(SpotifyImportWorker.KEY_TOTAL, 0)
                ImportStatus(
                    id = info.id.toString(),
                    isRunning = true,
                    message = if (total > 0) "Finding songs... $done of $total" else "Starting import...",
                    notFound = emptyList(),
                    isError = false,
                )
            }
        }
    }

    private companion object {
        const val UNIQUE_WORK_NAME = "spotify_import"
        const val IMPORT_TAG = "spotify_import"
        const val MAX_FILE_BYTES = 50L * 1024 * 1024
    }
}
