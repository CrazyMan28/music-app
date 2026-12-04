package com.crazyman28.musicapp.ui.navigation

/** Minimal percent-encoder for route path/query segments (was android.net.Uri.encode). */
private fun percentEncode(value: String): String = buildString {
    for (byte in value.encodeToByteArray()) {
        val c = byte.toInt().toChar()
        if (c.isLetterOrDigit() || c in "-_.~") append(c) else append("%").append((byte.toInt() and 0xFF).toString(16).padStart(2, '0').uppercase())
    }
}

sealed class Destination(val route: String) {
    data object Ask : Destination("ask?prompt={prompt}") {
        const val ARG_PROMPT = "prompt"
        const val BASE = "ask"
        fun routeFor(prompt: String? = null) = if (prompt.isNullOrBlank()) BASE else "ask?prompt=${percentEncode(prompt)}"
    }
    /** Chat list (AI tab). */
    data object AiChatList : Destination("aichat")
    /** Single chat conversation. Optional [prompt] seeds the composer. */
    data object AiChat : Destination("aichat/{chatId}?prompt={prompt}") {
        const val ARG_CHAT_ID = "chatId"
        const val ARG_PROMPT = "prompt"
        fun routeFor(chatId: Long, prompt: String? = null): String =
            if (prompt.isNullOrBlank()) "aichat/$chatId"
            else "aichat/$chatId?prompt=${percentEncode(prompt)}"
    }
    data object CandidatePicker : Destination("candidates")
    data object Library : Destination("library")
    data object Search : Destination("search?query={query}") {
        const val ARG_QUERY = "query"
        const val BASE = "search"
        fun routeFor(query: String? = null) = if (query.isNullOrBlank()) BASE else "search?query=${percentEncode(query)}"
    }
    data object PlaylistDetail : Destination("playlist/{playlistId}") {
        const val ARG_PLAYLIST_ID = "playlistId"
        fun routeFor(playlistId: Long) = "playlist/$playlistId"
    }
    data object Artist : Destination("artist/{name}") {
        const val ARG_NAME = "name"
        fun routeFor(name: String) = "artist/${percentEncode(name)}"
    }
    data object Settings : Destination("settings")
    data object Models : Destination("models")
    data object Sync : Destination("sync")
}
