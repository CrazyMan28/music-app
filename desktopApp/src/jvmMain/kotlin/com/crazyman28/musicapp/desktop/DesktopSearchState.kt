package com.crazyman28.musicapp.desktop

data class DesktopSearchState(
    val query: String = "",
    val submittedQuery: String? = null,
    val validationMessage: String? = null,
) {
    fun submit(rawQuery: String): DesktopSearchState {
        val normalizedQuery = rawQuery.trim()
        return if (normalizedQuery.isEmpty()) {
            copy(
                query = rawQuery,
                submittedQuery = null,
                validationMessage = "Enter a song or artist to search.",
            )
        } else {
            copy(
                query = rawQuery,
                submittedQuery = normalizedQuery,
                validationMessage = null,
            )
        }
    }
}
