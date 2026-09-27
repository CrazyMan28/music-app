package com.crazyman28.musicapp.data.newpipe

import com.crazyman28.musicapp.util.describe
import com.crazyman28.musicapp.util.logError
import kotlin.coroutines.cancellation.CancellationException
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import org.schabi.newpipe.extractor.MediaFormat
import org.schabi.newpipe.extractor.NewPipe
import org.schabi.newpipe.extractor.stream.AudioStream

data class ResolvedAudioStream(
    val url: String,
    val fileExtension: String,
    val averageBitrate: Int,
)

sealed class StreamResolveResult {
    data class Resolved(val stream: ResolvedAudioStream, val title: String) : StreamResolveResult()
    data class Failed(val message: String) : StreamResolveResult()
}

/** Resolves an actual downloadable audio stream URL for a YouTube video ID via NewPipeExtractor. */
class NewPipeStreamResolver(
    private val searchSource: NewPipeSearchSource = NewPipeSearchSource(),
) {

    /**
     * Resolves [videoId]; if YouTube won't serve that upload (label/VEVO videos often come back
     * UNPLAYABLE "This video is not available" to non-official clients) and a [fallbackTitle] is
     * given, tries other uploads of the same song from a search instead of failing the download.
     */
    suspend fun resolveAudioStream(
        videoId: String,
        fallbackTitle: String? = null,
        fallbackArtist: String? = null,
    ): StreamResolveResult {
        val primary = resolveSingle(videoId)
        if (primary is StreamResolveResult.Resolved || fallbackTitle.isNullOrBlank()) return primary

        val query = listOfNotNull(fallbackArtist?.takeIf { it.isNotBlank() }, fallbackTitle).joinToString(" ")
        val alternates = try {
            searchSource.search(query)
                .filter { it.videoId != videoId && isSameSong(fallbackTitle, it.title) }
                .take(MAX_ALTERNATES)
        } catch (t: Throwable) {
            if (t is CancellationException) throw t
            logError(TAG, "Fallback search for '$query' failed", t)
            emptyList()
        }
        for (candidate in alternates) {
            val alt = resolveSingle(candidate.videoId)
            if (alt is StreamResolveResult.Resolved) return alt
        }
        return primary
    }

    private suspend fun resolveSingle(videoId: String): StreamResolveResult = withContext(Dispatchers.IO) {
        NewPipeInit.ensureInitialized()
        try {
            val service = NewPipe.getService(YOUTUBE_SERVICE_NAME)
            val watchUrl = "https://www.youtube.com/watch?v=$videoId"
            val extractor = service.getStreamExtractor(watchUrl)
            extractor.fetchPage()

            val audioStreams = extractor.audioStreams
            val best = pickBestAudioStream(audioStreams)
                ?: return@withContext StreamResolveResult.Failed("No audio stream available for this video.")

            StreamResolveResult.Resolved(stream = best, title = extractor.name.orEmpty())
        } catch (t: Throwable) {
            if (t is CancellationException) throw t
            // Usually YouTube-side: bot checks, age/region restrictions, or signature cipher
            // changes that need a newer NewPipeExtractor. On desktop, NoClassDefFoundError
            // often means the packaged JRE is missing a JDK module Rhino needs (jdk.dynalink).
            logError(TAG, "Couldn't resolve audio stream for $videoId", t)
            StreamResolveResult.Failed("Couldn't resolve an audio stream: ${t.describe()}")
        }
    }

    /** Prefer M4A/AAC for broad device codec compatibility; fall back to WebM/Opus. */
    private fun pickBestAudioStream(streams: List<AudioStream>): ResolvedAudioStream? {
        if (streams.isEmpty()) return null

        val m4a = streams.filter { it.format == MediaFormat.M4A }
        val chosenGroup = m4a.ifEmpty { streams }
        val best = chosenGroup.maxByOrNull { it.averageBitrate } ?: return null

        val extension = when (best.format) {
            MediaFormat.M4A -> "m4a"
            MediaFormat.WEBMA, MediaFormat.WEBMA_OPUS -> "webm"
            MediaFormat.MP3 -> "mp3"
            MediaFormat.OGG, MediaFormat.OPUS -> "ogg"
            else -> "audio"
        }

        return ResolvedAudioStream(
            url = best.content,
            fileExtension = extension,
            averageBitrate = best.averageBitrate,
        )
    }

    internal companion object {
        private const val YOUTUBE_SERVICE_NAME = "YouTube"
        private const val TAG = "NewPipeStreamResolver"
        private const val MAX_ALTERNATES = 4

        /** True when [candidateTitle] contains the core of [wantedTitle] ("(Official Video)" etc. ignored). */
        fun isSameSong(wantedTitle: String, candidateTitle: String): Boolean {
            val wanted = normalize(wantedTitle)
            return wanted.isNotEmpty() && normalize(candidateTitle).contains(wanted)
        }

        private fun normalize(title: String): String =
            title.lowercase()
                .replace(Regex("[(\\[][^)\\]]*[)\\]]"), " ")
                .replace(Regex("[^\\p{L}\\p{N}]+"), " ")
                .trim()
    }
}
