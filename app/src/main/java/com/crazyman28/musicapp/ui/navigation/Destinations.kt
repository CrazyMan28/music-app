package com.crazyman28.musicapp.ui.navigation

import android.net.Uri

sealed class Destination(val route: String) {
    data object Ask : Destination("ask?prompt={prompt}") {
        const val ARG_PROMPT = "prompt"
        const val BASE = "ask"
        fun routeFor(prompt: String? = null) = if (prompt.isNullOrBlank()) BASE else "ask?prompt=${Uri.encode(prompt)}"
    }
    data object CandidatePicker : Destination("candidates")
    data object Library : Destination("library")
    data object Search : Destination("search?query={query}") {
        const val ARG_QUERY = "query"
        const val BASE = "search"
        fun routeFor(query: String? = null) = if (query.isNullOrBlank()) BASE else "search?query=${Uri.encode(query)}"
    }
    data object PlaylistDetail : Destination("playlist/{playlistId}") {
        const val ARG_PLAYLIST_ID = "playlistId"
        fun routeFor(playlistId: Long) = "playlist/$playlistId"
    }
    data object Artist : Destination("artist/{name}") {
        const val ARG_NAME = "name"
        fun routeFor(name: String) = "artist/${Uri.encode(name)}"
    }
    data object Settings : Destination("settings")
    data object Models : Destination("models")
}
