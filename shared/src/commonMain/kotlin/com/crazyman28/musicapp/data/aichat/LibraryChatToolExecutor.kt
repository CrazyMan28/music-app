package com.crazyman28.musicapp.data.aichat

import com.crazyman28.musicapp.data.db.SongEntity
import com.crazyman28.musicapp.data.model.SongCandidate
import com.crazyman28.musicapp.data.model.SongQuery
import com.crazyman28.musicapp.data.repository.DownloadRepository
import com.crazyman28.musicapp.data.repository.LabelRepository
import com.crazyman28.musicapp.data.repository.PlaylistRepository
import com.crazyman28.musicapp.data.repository.SongSearchRepository
import com.crazyman28.musicapp.util.NetworkResult
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.booleanOrNull
import kotlinx.serialization.json.buildJsonArray
import kotlinx.serialization.json.buildJsonObject
import kotlinx.serialization.json.contentOrNull
import kotlinx.serialization.json.intOrNull
import kotlinx.serialization.json.jsonPrimitive
import kotlinx.serialization.json.longOrNull
import kotlinx.serialization.json.put

class LibraryChatToolExecutor(
    private val playlistRepository: PlaylistRepository,
    private val labelRepository: LabelRepository,
    private val songSearchRepository: SongSearchRepository,
    private val downloadRepository: DownloadRepository,
) {
    private val json = Json { ignoreUnknownKeys = true; isLenient = true }

    // video_id -> the real search_online result it came from. download_song only trusts a video_id
    // found here instead of whatever title/channel the model passes: without this, a hallucinated
    // or misremembered video_id queues a WorkManager job that can never resolve a stream, so the
    // download silently fails - unlike the Ask screen's button, which only ever downloads a
    // candidate it already resolved via search.
    private val searchResultsMutex = Mutex()
    private val recentSearchResults = LinkedHashMap<String, SongCandidate>()

    suspend fun execute(name: String, argumentsJson: String): String {
        val args = runCatching { json.parseToJsonElement(argumentsJson) as? JsonObject }.getOrNull()
            ?: return errorJson("Invalid tool arguments JSON.")
        return try {
            when (name) {
                "list_library" -> listLibrary(args.int("limit") ?: 40)
                "search_library" -> searchLibrary(args.string("query").orEmpty(), args.int("limit") ?: 30)
                "list_playlists" -> listPlaylists()
                "search_playlists" -> searchPlaylists(args.string("query").orEmpty())
                "playlist_songs" -> playlistSongs(args.long("playlist_id") ?: return missing("playlist_id"))
                "create_playlist" -> createPlaylist(args.string("name").orEmpty())
                "rename_playlist" -> renamePlaylist(
                    args.long("playlist_id") ?: return missing("playlist_id"),
                    args.string("name").orEmpty(),
                )
                "delete_playlist" -> deletePlaylist(args.long("playlist_id") ?: return missing("playlist_id"))
                "add_to_playlist" -> addToPlaylist(
                    args.long("playlist_id") ?: return missing("playlist_id"),
                    args.long("song_id") ?: return missing("song_id"),
                )
                "remove_from_playlist" -> removeFromPlaylist(
                    args.long("playlist_id") ?: return missing("playlist_id"),
                    args.long("song_id") ?: return missing("song_id"),
                )
                "delete_song" -> deleteSong(args.long("song_id") ?: return missing("song_id"))
                "toggle_liked" -> toggleLiked(args.long("song_id") ?: return missing("song_id"))
                "list_labels" -> listLabels()
                "label_song" -> labelSong(
                    args.long("song_id") ?: return missing("song_id"),
                    args.string("label").orEmpty(),
                )
                "unlabel_song" -> unlabelSong(
                    args.long("song_id") ?: return missing("song_id"),
                    args.string("label").orEmpty(),
                )
                "songs_with_label" -> songsWithLabel(args.string("label").orEmpty())
                "organize_by_artist" -> organizeByArtist(
                    args.string("artist_query"),
                    args.boolean("dry_run") == true,
                )
                "search_online" -> searchOnline(args.string("query").orEmpty(), args.int("max_results") ?: 5)
                "download_song" -> downloadSong(args)
                else -> errorJson("Unknown tool: $name")
            }
        } catch (t: Throwable) {
            errorJson(t.message ?: "Tool failed.")
        }
    }

    private suspend fun listLibrary(limit: Int): String {
        val songs = playlistRepository.allSongs().first().take(limit.coerceIn(1, 100))
        return okJson("songs", songs.map { it.toJson() })
    }

    private suspend fun searchLibrary(query: String, limit: Int): String {
        if (query.isBlank()) return errorJson("query is required")
        // PlaylistRepository doesn't expose songDao search; filter in memory for commonMain purity,
        // or use allSongs. Prefer filtering allSongs so we don't need dao injection.
        val songs = playlistRepository.allSongs().first()
            .filter {
                it.title.contains(query, ignoreCase = true) || it.artist.contains(query, ignoreCase = true)
            }
            .take(limit.coerceIn(1, 100))
        return okJson("songs", songs.map { it.toJson() })
    }

    private suspend fun listPlaylists(): String {
        val summaries = playlistRepository.playlistSummaries().first()
        return okJson(
            "playlists",
            summaries.map {
                buildJsonObject {
                    put("id", it.id)
                    put("name", it.name)
                    put("song_count", it.songCount)
                    put("is_liked", it.isLiked)
                }
            },
        )
    }

    private suspend fun searchPlaylists(query: String): String {
        if (query.isBlank()) return errorJson("query is required")
        val matches = playlistRepository.playlistSummaries().first()
            .filter { it.name.contains(query, ignoreCase = true) }
        return okJson(
            "playlists",
            matches.map {
                buildJsonObject {
                    put("id", it.id)
                    put("name", it.name)
                    put("song_count", it.songCount)
                    put("is_liked", it.isLiked)
                }
            },
        )
    }

    private suspend fun playlistSongs(playlistId: Long): String {
        val playlist = playlistRepository.playlist(playlistId).first()
            ?: return errorJson("Playlist $playlistId not found.")
        val songs = playlistRepository.songsInPlaylist(playlistId).first()
        return buildJsonObject {
            put("ok", true)
            put("playlist", buildJsonObject {
                put("id", playlist.id)
                put("name", playlist.name)
            })
            put("songs", buildJsonArray { songs.forEach { add(it.toJson()) } })
        }.toString()
    }

    private suspend fun createPlaylist(name: String): String {
        if (name.isBlank()) return errorJson("name is required")
        val id = playlistRepository.createPlaylist(name.trim())
        return buildJsonObject {
            put("ok", true)
            put("playlist_id", id)
            put("name", name.trim())
        }.toString()
    }

    private suspend fun renamePlaylist(id: Long, name: String): String {
        if (name.isBlank()) return errorJson("name is required")
        val playlist = playlistRepository.playlist(id).first()
            ?: return errorJson("Playlist $id not found.")
        playlistRepository.renamePlaylist(id, name.trim())
        return buildJsonObject {
            put("ok", true)
            put("playlist_id", id)
            put("old_name", playlist.name)
            put("name", name.trim())
        }.toString()
    }

    private suspend fun deletePlaylist(id: Long): String {
        val playlist = playlistRepository.playlist(id).first()
            ?: return errorJson("Playlist $id not found.")
        if (playlistRepository.isLikedPlaylist(id)) {
            return errorJson("Cannot delete the Liked Songs playlist.")
        }
        // Never delete from a tool call alone — the chat UI must collect an explicit tap.
        return buildJsonObject {
            put("ok", false)
            put("needs_user_confirm", true)
            put("action", "delete_playlist")
            put("target_id", id)
            put("label", playlist.name)
            put("message", "Waiting for you to tap Confirm in the app to delete playlist \"${playlist.name}\".")
        }.toString()
    }

    private suspend fun addToPlaylist(playlistId: Long, songId: Long): String {
        val song = findSong(songId) ?: return errorJson("Song $songId not found.")
        playlistRepository.playlist(playlistId).first() ?: return errorJson("Playlist $playlistId not found.")
        playlistRepository.addSongToPlaylist(playlistId, songId)
        return buildJsonObject {
            put("ok", true)
            put("song_id", songId)
            put("title", song.title)
            put("playlist_id", playlistId)
        }.toString()
    }

    private suspend fun removeFromPlaylist(playlistId: Long, songId: Long): String {
        playlistRepository.removeSongFromPlaylist(playlistId, songId)
        return buildJsonObject {
            put("ok", true)
            put("removed_song_id", songId)
            put("playlist_id", playlistId)
        }.toString()
    }

    private suspend fun deleteSong(songId: Long): String {
        val song = findSong(songId) ?: return errorJson("Song $songId not found.")
        // Never delete from a tool call alone — the chat UI must collect an explicit tap.
        return buildJsonObject {
            put("ok", false)
            put("needs_user_confirm", true)
            put("action", "delete_song")
            put("target_id", songId)
            put("label", "${song.title} · ${song.artist}")
            put("message", "Waiting for you to tap Confirm in the app to delete \"${song.title}\" by ${song.artist}.")
        }.toString()
    }

    private suspend fun toggleLiked(songId: Long): String {
        findSong(songId) ?: return errorJson("Song $songId not found.")
        val liked = playlistRepository.toggleLiked(songId)
        return buildJsonObject {
            put("ok", true)
            put("song_id", songId)
            put("liked", liked)
        }.toString()
    }

    private suspend fun listLabels(): String {
        val labels = labelRepository.allLabels()
        return okJson(
            "labels",
            labels.map {
                buildJsonObject {
                    put("id", it.id)
                    put("name", it.name)
                }
            },
        )
    }

    private suspend fun labelSong(songId: Long, label: String): String {
        if (label.isBlank()) return errorJson("label is required")
        val created = labelRepository.addLabelToSong(songId, label)
        return buildJsonObject {
            put("ok", true)
            put("song_id", songId)
            put("label", created.name)
            put("label_id", created.id)
        }.toString()
    }

    private suspend fun unlabelSong(songId: Long, label: String): String {
        if (label.isBlank()) return errorJson("label is required")
        val removed = labelRepository.removeLabelFromSong(songId, label)
        return buildJsonObject {
            put("ok", removed)
            put("song_id", songId)
            put("label", label.trim())
        }.toString()
    }

    private suspend fun songsWithLabel(label: String): String {
        if (label.isBlank()) return errorJson("label is required")
        val songs = labelRepository.songsWithLabel(label)
        return okJson("songs", songs.map { it.toJson() })
    }

    private suspend fun organizeByArtist(artistQuery: String?, dryRun: Boolean): String {
        val all = playlistRepository.allSongs().first()
        val filtered = if (artistQuery.isNullOrBlank()) {
            all
        } else {
            all.filter { it.artist.contains(artistQuery, ignoreCase = true) }
        }
        val byArtist = filtered.groupBy { it.artist.ifBlank { "Unknown Artist" } }
            .filterKeys { it.isNotBlank() }
            .toSortedMap(String.CASE_INSENSITIVE_ORDER)
        if (dryRun) {
            return buildJsonObject {
                put("ok", true)
                put("dry_run", true)
                put(
                    "plan",
                    buildJsonArray {
                        byArtist.forEach { (artist, songs) ->
                            add(
                                buildJsonObject {
                                    put("artist", artist)
                                    put("song_count", songs.size)
                                },
                            )
                        }
                    },
                )
            }.toString()
        }
        val created = mutableListOf<JsonObject>()
        byArtist.forEach { (artist, songs) ->
            val playlistId = playlistRepository.findOrCreatePlaylist(artist)
            songs.forEach { playlistRepository.addSongToPlaylist(playlistId, it.id) }
            created += buildJsonObject {
                put("artist", artist)
                put("playlist_id", playlistId)
                put("song_count", songs.size)
            }
        }
        return okJson("organized", created)
    }

    private suspend fun searchOnline(query: String, maxResults: Int): String {
        if (query.isBlank()) return errorJson("query is required")
        val limit = maxResults.coerceIn(1, 10)
        return when (val result = songSearchRepository.search(
            SongQuery(title = query, artist = "", alternates = emptyList(), searchQuery = query),
            maxResults = limit,
        )) {
            is NetworkResult.Success -> {
                rememberSearchResults(result.data)
                okJson(
                    "candidates",
                    result.data.map { c ->
                        buildJsonObject {
                            put("video_id", c.videoId)
                            put("title", c.title)
                            put("channel", c.channelName)
                            c.durationSec?.let { put("duration_sec", it) }
                            c.thumbnailUrl?.let { put("thumbnail_url", it) }
                            put("score", c.score)
                        }
                    },
                )
            }
            is NetworkResult.Error -> errorJson(result.message)
            is NetworkResult.Loading -> errorJson("Search still loading.")
        }
    }

    private suspend fun rememberSearchResults(candidates: List<SongCandidate>) {
        searchResultsMutex.withLock {
            candidates.forEach { candidate ->
                recentSearchResults.remove(candidate.videoId)
                recentSearchResults[candidate.videoId] = candidate
            }
            while (recentSearchResults.size > MAX_REMEMBERED_CANDIDATES) {
                val oldest = recentSearchResults.keys.firstOrNull() ?: break
                recentSearchResults.remove(oldest)
            }
        }
    }

    private suspend fun downloadSong(args: JsonObject): String {
        val videoId = args.string("video_id") ?: return missing("video_id")
        val candidate = searchResultsMutex.withLock { recentSearchResults[videoId] }
            ?: return errorJson(
                "video_id \"$videoId\" wasn't returned by search_online in this conversation. " +
                    "Call search_online first and pass one of its exact video_id values.",
            )
        val artist = args.string("artist")?.ifBlank { null } ?: candidate.channelName
        val playlistId = args.long("playlist_id")
        val workId = downloadRepository.startDownload(candidate, artist, playlistId)
        return buildJsonObject {
            put("ok", true)
            put("queued", true)
            put("work_id", workId)
            put("video_id", candidate.videoId)
            put("title", candidate.title)
            put("artist", artist)
            if (playlistId != null) put("playlist_id", playlistId)
        }.toString()
    }

    private suspend fun findSong(id: Long): SongEntity? =
        playlistRepository.allSongs().first().firstOrNull { it.id == id }

    private fun SongEntity.toJson() = buildJsonObject {
        put("id", id)
        put("title", title)
        put("artist", artist)
        put("duration_ms", durationMs)
    }

    private fun okJson(key: String, values: List<JsonObject>): String = buildJsonObject {
        put("ok", true)
        put(key, buildJsonArray { values.forEach { add(it) } })
        put("count", values.size)
    }.toString()

    private fun errorJson(message: String): String = buildJsonObject {
        put("ok", false)
        put("error", message)
    }.toString()

    private fun missing(field: String) = errorJson("$field is required")

    private fun JsonObject.string(key: String): String? =
        this[key]?.jsonPrimitive?.contentOrNull

    private fun JsonObject.int(key: String): Int? =
        this[key]?.jsonPrimitive?.intOrNull

    private fun JsonObject.long(key: String): Long? =
        this[key]?.jsonPrimitive?.longOrNull ?: this[key]?.jsonPrimitive?.intOrNull?.toLong()

    private fun JsonObject.boolean(key: String): Boolean? =
        this[key]?.jsonPrimitive?.booleanOrNull

    private companion object {
        const val MAX_REMEMBERED_CANDIDATES = 50
    }
}
