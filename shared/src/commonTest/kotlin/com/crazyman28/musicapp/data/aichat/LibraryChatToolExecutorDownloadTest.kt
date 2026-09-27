package com.crazyman28.musicapp.data.aichat

import com.crazyman28.musicapp.data.db.LabelDao
import com.crazyman28.musicapp.data.db.LabelEntity
import com.crazyman28.musicapp.data.db.PlaylistDao
import com.crazyman28.musicapp.data.db.PlaylistEntity
import com.crazyman28.musicapp.data.db.PlaylistSongCrossRefDao
import com.crazyman28.musicapp.data.db.SongDao
import com.crazyman28.musicapp.data.db.SongEntity
import com.crazyman28.musicapp.data.db.SongLabelCrossRef
import com.crazyman28.musicapp.data.model.CandidateSource
import com.crazyman28.musicapp.data.model.SearchCursor
import com.crazyman28.musicapp.data.model.SearchPage
import com.crazyman28.musicapp.data.model.SongCandidate
import com.crazyman28.musicapp.data.model.SongQuery
import com.crazyman28.musicapp.data.repository.DownloadRepository
import com.crazyman28.musicapp.data.repository.LabelRepository
import com.crazyman28.musicapp.data.repository.PlaylistRepository
import com.crazyman28.musicapp.data.repository.SongSearchRepository
import com.crazyman28.musicapp.data.settings.AppPreferences
import com.crazyman28.musicapp.data.settings.KeyValueStore
import com.crazyman28.musicapp.util.NetworkResult
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertNull
import kotlin.test.assertTrue
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.flowOf
import kotlinx.coroutines.runBlocking
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.booleanOrNull
import kotlinx.serialization.json.contentOrNull
import kotlinx.serialization.json.jsonPrimitive

/**
 * Guards the regression where the AI chat's download_song tool trusted whatever video_id/title/
 * channel the model passed, so a hallucinated id queued a download that could never resolve a
 * stream - unlike the Ask screen's button, which only ever downloads a candidate it already
 * resolved via search.
 */
class LibraryChatToolExecutorDownloadTest {
    private val json = Json { ignoreUnknownKeys = true; isLenient = true }

    private fun newExecutor(searchRepository: SongSearchRepository, downloadRepository: FakeDownloadRepository): LibraryChatToolExecutor {
        val prefs = FakeKeyValueStore()
        val appPreferences = AppPreferences(prefs)
        val playlistRepository = PlaylistRepository(FakePlaylistDao(), FakeSongDao(), FakeCrossRefDao(), appPreferences)
        val labelRepository = LabelRepository(FakeLabelDao(), FakeSongDao())
        return LibraryChatToolExecutor(playlistRepository, labelRepository, searchRepository, downloadRepository)
    }

    @Test
    fun downloadSongRejectsAVideoIdThatWasNeverSearched() = runBlocking {
        val downloadRepository = FakeDownloadRepository()
        val executor = newExecutor(FakeSongSearchRepository(emptyList()), downloadRepository)

        val result = executor.execute("download_song", """{"video_id":"hallucinated123"}""")
        val obj = json.parseToJsonElement(result) as JsonObject

        assertFalse(obj["ok"]?.jsonPrimitive?.booleanOrNull ?: true)
        assertTrue(obj["error"]?.jsonPrimitive?.contentOrNull.orEmpty().contains("search_online"))
        assertNull(downloadRepository.lastStarted, "must not queue a download for an unverified video_id")
    }

    @Test
    fun downloadSongQueuesTheExactCandidateFromSearchOnline() = runBlocking {
        val candidate = SongCandidate(
            videoId = "abc123",
            title = "Real Song",
            channelName = "Real Channel",
            durationSec = 210,
            thumbnailUrl = "https://example.com/thumb.jpg",
            source = CandidateSource.NEWPIPE,
        )
        val downloadRepository = FakeDownloadRepository()
        val executor = newExecutor(FakeSongSearchRepository(listOf(candidate)), downloadRepository)

        val searchResult = executor.execute("search_online", """{"query":"real song"}""")
        assertTrue((json.parseToJsonElement(searchResult) as JsonObject)["ok"]?.jsonPrimitive?.booleanOrNull == true)

        val downloadResult = executor.execute("download_song", """{"video_id":"abc123"}""")
        val obj = json.parseToJsonElement(downloadResult) as JsonObject

        assertTrue(obj["ok"]?.jsonPrimitive?.booleanOrNull == true)
        assertEquals(candidate, downloadRepository.lastStarted?.first)
        assertEquals("Real Channel", downloadRepository.lastStarted?.second)
    }
}

private class FakeSongSearchRepository(private val results: List<SongCandidate>) : SongSearchRepository {
    override suspend fun search(query: SongQuery, onDeviceOnly: Boolean, maxResults: Int): NetworkResult<List<SongCandidate>> =
        NetworkResult.Success(results.take(maxResults))

    override suspend fun searchPage(query: String, cursor: SearchCursor?): NetworkResult<SearchPage> =
        NetworkResult.Success(SearchPage(results, null))
}

private class FakeDownloadRepository : DownloadRepository {
    var lastStarted: Pair<SongCandidate, String>? = null
        private set

    override val dismissedIds: StateFlow<Set<String>> = MutableStateFlow(emptySet<String>()).asStateFlow()

    override fun startDownload(candidate: SongCandidate, artist: String, targetPlaylistId: Long?, appendIfPending: Boolean): String {
        lastStarted = candidate to artist
        return "work_${candidate.videoId}"
    }

    override fun observeDownloads(): Flow<List<com.crazyman28.musicapp.data.model.DownloadItem>> = flowOf(emptyList())
    override fun cancel(videoId: String) = Unit
    override fun retry(item: com.crazyman28.musicapp.data.model.DownloadItem) = Unit
    override fun dismiss(workId: String) = Unit
    override fun clearFinished() = Unit
}

private class FakeKeyValueStore : KeyValueStore {
    private val strings = mutableMapOf<String, String?>()
    private val booleans = mutableMapOf<String, Boolean>()
    private val longs = mutableMapOf<String, Long>()

    override fun getString(key: String, default: String?): String? = strings[key] ?: default
    override fun putString(key: String, value: String?) { strings[key] = value }
    override fun getBoolean(key: String, default: Boolean): Boolean = booleans[key] ?: default
    override fun putBoolean(key: String, value: Boolean) { booleans[key] = value }
    override fun getLong(key: String, default: Long): Long = longs[key] ?: default
    override fun putLong(key: String, value: Long) { longs[key] = value }
}

private class FakePlaylistDao : PlaylistDao {
    override suspend fun insert(playlist: PlaylistEntity): Long = error("not used in this test")
    override suspend fun rename(id: Long, name: String) = error("not used in this test")
    override suspend fun delete(id: Long) = error("not used in this test")
    override fun getAllPlaylists(): Flow<List<PlaylistEntity>> = flowOf(emptyList())
    override suspend fun getAllOnce(): List<PlaylistEntity> = emptyList()
    override suspend fun search(query: String, limit: Int): List<PlaylistEntity> = emptyList()
    override suspend fun findByName(name: String): PlaylistEntity? = null
    override fun getPlaylistById(id: Long): Flow<PlaylistEntity?> = flowOf(null)
    override suspend fun findById(id: Long): PlaylistEntity? = null
}

private class FakeSongDao : SongDao {
    override suspend fun insert(song: SongEntity): Long = error("not used in this test")
    override suspend fun delete(song: SongEntity) = error("not used in this test")
    override suspend fun getById(id: Long): SongEntity? = null
    override fun getAll(): Flow<List<SongEntity>> = flowOf(emptyList())
    override suspend fun getAllOnce(): List<SongEntity> = emptyList()
    override suspend fun search(query: String, limit: Int): List<SongEntity> = emptyList()
    override suspend fun findBySourceVideoId(sourceVideoId: String): SongEntity? = null
    override suspend fun updateDurationIfUnknown(id: Long, durationMs: Long) = error("not used in this test")
}

private class FakeCrossRefDao : PlaylistSongCrossRefDao {
    override suspend fun addSongToPlaylist(ref: com.crazyman28.musicapp.data.db.PlaylistSongCrossRef) = error("not used in this test")
    override suspend fun removeSongFromPlaylist(playlistId: Long, songId: Long) = error("not used in this test")
    override fun getSongsForPlaylist(playlistId: Long): Flow<List<SongEntity>> = flowOf(emptyList())
    override suspend fun getSongsForPlaylistOnce(playlistId: Long): List<SongEntity> = emptyList()
    override fun getPlaylistsForSong(songId: Long): Flow<List<PlaylistEntity>> = flowOf(emptyList())
    override fun playlistArtworkRows(): Flow<List<com.crazyman28.musicapp.data.db.PlaylistArtworkRow>> = flowOf(emptyList())
    override fun playlistIdsForSong(songId: Long): Flow<List<Long>> = flowOf(emptyList())
    override suspend fun isInPlaylist(playlistId: Long, songId: Long): Boolean = false
    override suspend fun nextPosition(playlistId: Long): Int = 0
}

private class FakeLabelDao : LabelDao {
    override suspend fun insert(label: LabelEntity): Long = error("not used in this test")
    override fun observeAll(): Flow<List<LabelEntity>> = flowOf(emptyList())
    override suspend fun getAll(): List<LabelEntity> = emptyList()
    override suspend fun findByName(name: String): LabelEntity? = null
    override suspend fun findById(id: Long): LabelEntity? = null
    override suspend fun delete(id: Long) = error("not used in this test")
    override suspend fun labelsForSong(songId: Long): List<LabelEntity> = emptyList()
    override suspend fun addSongLabel(crossRef: SongLabelCrossRef) = error("not used in this test")
    override suspend fun removeSongLabel(songId: Long, labelId: Long) = error("not used in this test")
    override suspend fun songIdsForLabel(labelId: Long): List<Long> = emptyList()
    override suspend fun isLabeled(songId: Long, labelId: Long): Boolean = false
}
