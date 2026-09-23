package com.crazyman28.musicapp.data.spotify

import com.crazyman28.musicapp.ui.library.ImportStatus
import com.crazyman28.musicapp.util.PlatformFileRef
import kotlinx.coroutines.flow.Flow

sealed interface ImportStartResult {
    data class Started(val playlistCount: Int, val trackCount: Int) : ImportStartResult
    data class Failed(val message: String) : ImportStartResult
}

/** Imports a Spotify library export (ZIP or playlist CSV) and queues matched songs for download.
 * Android's actual runs the import through WorkManager; desktop's (Stage D) will use the common
 * background job queue - see the project plan. */
interface SpotifyImportRepository {
    /** Reads and parses the picked file, then queues the matched tracks for download. */
    suspend fun startImport(fileRef: PlatformFileRef): ImportStartResult

    /** The most relevant import to show (a running one, else the newest finished one). */
    fun observeImportStatus(dismissedIds: Flow<Set<String>>): Flow<ImportStatus?>
}
