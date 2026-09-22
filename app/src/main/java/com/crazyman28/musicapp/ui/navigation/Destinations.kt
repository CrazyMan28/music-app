package com.crazyman28.musicapp.ui.navigation

sealed class Destination(val route: String) {
    data object Ask : Destination("ask")
    data object CandidatePicker : Destination("candidates")
    data object Library : Destination("library")
    data object PlaylistDetail : Destination("playlist/{playlistId}") {
        const val ARG_PLAYLIST_ID = "playlistId"
        fun routeFor(playlistId: Long) = "playlist/$playlistId"
    }
    data object Settings : Destination("settings")
}
