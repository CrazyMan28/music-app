package com.crazyman28.musicapp.data.aichat

import com.crazyman28.musicapp.data.mistral.ChatTool
import com.crazyman28.musicapp.data.mistral.booleanProp
import com.crazyman28.musicapp.data.mistral.functionTool
import com.crazyman28.musicapp.data.mistral.integerProp
import com.crazyman28.musicapp.data.mistral.stringProp
import com.crazyman28.musicapp.data.mistral.toolParams

object LibraryChatTools {
    val SYSTEM_PROMPT = """
You are the in-app music assistant for this user's local library on their device.
You can chat casually AND take actions with tools: browse/search the library and playlists,
create/rename/delete playlists, add/remove songs from playlists, label songs, delete songs
from the device, like/unlike songs, search online for music, and queue downloads into the library.

Rules:
- Prefer tools over guessing about what is on the device.
- When organizing, confirm your plan briefly then execute.
- Destructive deletes (songs or playlists) never run from a tool call alone. Tools only request
  confirmation; the user must tap Confirm in the app UI. Tell them that clearly.
- Keep replies concise and helpful. After tools run, summarize what changed.
- Song and playlist ids come from tool results — use those ids in later tool calls.
- To download a song, always call search_online first and pick a video_id from its results —
  download_song rejects any video_id it didn't return.
- You may just chat if the user is not asking for library changes.
""".trimIndent()

    val DEFINITIONS: List<ChatTool> = listOf(
        tool(
            "list_library",
            "List songs in the local library (newest first).",
            toolParams(
                "limit" to integerProp("Max songs to return (default 40, max 100)"),
            ),
        ),
        tool(
            "search_library",
            "Search local songs by title or artist.",
            toolParams(
                "query" to stringProp("Search text"),
                "limit" to integerProp("Max results (default 30)"),
                required = listOf("query"),
            ),
        ),
        tool(
            "list_playlists",
            "List all playlists with song counts.",
            toolParams(),
        ),
        tool(
            "search_playlists",
            "Search playlists by name.",
            toolParams(
                "query" to stringProp("Playlist name search"),
                required = listOf("query"),
            ),
        ),
        tool(
            "playlist_songs",
            "List songs in a playlist.",
            toolParams(
                "playlist_id" to integerProp("Playlist id"),
                required = listOf("playlist_id"),
            ),
        ),
        tool(
            "create_playlist",
            "Create a new empty playlist.",
            toolParams(
                "name" to stringProp("Playlist name"),
                required = listOf("name"),
            ),
        ),
        tool(
            "rename_playlist",
            "Rename an existing playlist.",
            toolParams(
                "playlist_id" to integerProp("Playlist id"),
                "name" to stringProp("New name"),
                required = listOf("playlist_id", "name"),
            ),
        ),
        tool(
            "delete_playlist",
            "Request deletion of a playlist. Does not delete immediately — the app asks the user to Confirm.",
            toolParams(
                "playlist_id" to integerProp("Playlist id"),
                required = listOf("playlist_id"),
            ),
        ),
        tool(
            "add_to_playlist",
            "Add a library song to a playlist.",
            toolParams(
                "playlist_id" to integerProp("Playlist id"),
                "song_id" to integerProp("Song id"),
                required = listOf("playlist_id", "song_id"),
            ),
        ),
        tool(
            "remove_from_playlist",
            "Remove a song from a playlist (does not delete the song file).",
            toolParams(
                "playlist_id" to integerProp("Playlist id"),
                "song_id" to integerProp("Song id"),
                required = listOf("playlist_id", "song_id"),
            ),
        ),
        tool(
            "delete_song",
            "Request deletion of a song from the device. Does not delete immediately — the app asks the user to Confirm.",
            toolParams(
                "song_id" to integerProp("Song id"),
                required = listOf("song_id"),
            ),
        ),
        tool(
            "toggle_liked",
            "Add or remove a song from Liked Songs.",
            toolParams(
                "song_id" to integerProp("Song id"),
                required = listOf("song_id"),
            ),
        ),
        tool(
            "list_labels",
            "List all song labels/tags.",
            toolParams(),
        ),
        tool(
            "label_song",
            "Add a label/tag to a song (creates the label if needed).",
            toolParams(
                "song_id" to integerProp("Song id"),
                "label" to stringProp("Label name, e.g. workout, chill, favorites"),
                required = listOf("song_id", "label"),
            ),
        ),
        tool(
            "unlabel_song",
            "Remove a label from a song.",
            toolParams(
                "song_id" to integerProp("Song id"),
                "label" to stringProp("Label name"),
                required = listOf("song_id", "label"),
            ),
        ),
        tool(
            "songs_with_label",
            "List songs that have a given label.",
            toolParams(
                "label" to stringProp("Label name"),
                required = listOf("label"),
            ),
        ),
        tool(
            "organize_by_artist",
            "For each distinct artist in the library (or matching query), create a playlist named after the artist and add their songs.",
            toolParams(
                "artist_query" to stringProp("Optional: only organize artists matching this text"),
                "dry_run" to booleanProp("If true, only report the plan without creating playlists"),
            ),
        ),
        tool(
            "search_online",
            "Search online for songs to download (YouTube/NewPipe).",
            toolParams(
                "query" to stringProp("Search query"),
                "max_results" to integerProp("Max candidates (default 5, max 10)"),
                required = listOf("query"),
            ),
        ),
        tool(
            "download_song",
            "Queue a download of an online search candidate into the library (and optional playlist). " +
                "video_id must be one returned by search_online earlier in this conversation - call " +
                "search_online first, this call fails otherwise.",
            toolParams(
                "video_id" to stringProp("An exact video_id from a prior search_online result"),
                "playlist_id" to integerProp("Optional playlist to add into"),
                "artist" to stringProp("Artist name to store (defaults to the search result's channel)"),
                required = listOf("video_id"),
            ),
        ),
    )

    private fun tool(name: String, description: String, parameters: kotlinx.serialization.json.JsonObject) =
        functionTool(name = name, description = description, parameters = parameters)
}
