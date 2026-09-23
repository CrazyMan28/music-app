package com.crazyman28.musicapp.data.youtube

import kotlinx.serialization.SerialName
import kotlinx.serialization.Serializable

@Serializable
data class YouTubeSearchResponse(
    val items: List<Item> = emptyList(),
    val nextPageToken: String? = null,
) {
    @Serializable
    data class Item(
        val id: Id? = null,
        val snippet: Snippet? = null,
    )

    @Serializable
    data class Id(
        val videoId: String? = null,
    )

    @Serializable
    data class Snippet(
        val title: String? = null,
        val channelTitle: String? = null,
        val thumbnails: Thumbnails? = null,
    )

    @Serializable
    data class Thumbnails(
        val default: Thumbnail? = null,
        val medium: Thumbnail? = null,
    )

    @Serializable
    data class Thumbnail(
        val url: String? = null,
    )
}

@Serializable
data class YouTubeErrorResponse(
    val error: ErrorBody? = null,
) {
    @Serializable
    data class ErrorBody(
        val code: Int? = null,
        val errors: List<ErrorDetail> = emptyList(),
    )

    @Serializable
    data class ErrorDetail(
        val reason: String? = null,
        @SerialName("message") val message: String? = null,
    )
}
