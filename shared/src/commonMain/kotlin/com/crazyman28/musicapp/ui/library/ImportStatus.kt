package com.crazyman28.musicapp.ui.library

/** One Spotify upload, as shown in the Library's import card. */
data class ImportStatus(
    val id: String,
    val isRunning: Boolean,
    val message: String,
    /** Songs that couldn't be matched (at most the first 20). */
    val notFound: List<String>,
    val isError: Boolean,
)

fun importDoneMessage(queued: Int, playlists: Int, missing: Int): String {
    val songs = if (queued == 1) "1 song" else "$queued songs"
    val lists = if (playlists == 1) "1 playlist" else "$playlists playlists"
    val base = "Imported $songs into $lists. They're downloading below."
    return if (missing > 0) "$base $missing couldn't be found." else base
}
