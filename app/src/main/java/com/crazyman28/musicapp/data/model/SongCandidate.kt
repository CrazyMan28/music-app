package com.crazyman28.musicapp.data.model

enum class CandidateSource { YOUTUBE_API, NEWPIPE }

data class SongCandidate(
    val videoId: String,
    val title: String,
    val channelName: String,
    val durationSec: Long?,
    val thumbnailUrl: String?,
    val source: CandidateSource,
    val score: Double = 0.0,
)
