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
class NewPipeStreamResolver() {

    suspend fun resolveAudioStream(videoId: String): StreamResolveResult = withContext(Dispatchers.IO) {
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

    private companion object {
        const val YOUTUBE_SERVICE_NAME = "YouTube"
        const val TAG = "NewPipeStreamResolver"
    }
}
