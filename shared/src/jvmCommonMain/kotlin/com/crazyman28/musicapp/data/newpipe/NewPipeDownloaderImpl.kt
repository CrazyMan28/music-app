package com.crazyman28.musicapp.data.newpipe

import okhttp3.OkHttpClient
import okhttp3.Request as OkRequest
import okhttp3.RequestBody.Companion.toRequestBody
import org.schabi.newpipe.extractor.downloader.Downloader
import org.schabi.newpipe.extractor.downloader.Request as NewPipeRequest
import org.schabi.newpipe.extractor.downloader.Response as NewPipeResponse

/**
 * NewPipeExtractor's [Downloader] contract implemented over the app's shared OkHttp client, so
 * search/extraction requests and the eventual audio-stream download reuse the exact same
 * client config (headers, connection pool) - resolved googlevideo.com stream URLs can otherwise
 * 403 if downloaded with a different User-Agent than the one that resolved them.
 */
class NewPipeDownloaderImpl(private val client: OkHttpClient) : Downloader() {

    override fun execute(request: NewPipeRequest): NewPipeResponse {
        val builder = OkRequest.Builder().url(request.url())

        val dataToSend = request.dataToSend()
        val body = dataToSend?.toRequestBody(null)

        when (request.httpMethod()) {
            "GET" -> builder.get()
            "HEAD" -> builder.head()
            "POST" -> builder.post(body ?: ByteArray(0).toRequestBody(null))
            else -> builder.method(request.httpMethod(), body)
        }

        request.headers().forEach { (name, values) ->
            values.forEach { value -> builder.addHeader(name, value) }
        }
        if (builder.build().header("User-Agent") == null) {
            builder.header("User-Agent", USER_AGENT)
        }

        client.newCall(builder.build()).execute().use { response ->
            val responseBody = response.body?.string()
            return NewPipeResponse(
                response.code,
                response.message,
                response.headers.toMultimap(),
                responseBody,
                response.request.url.toString(),
            )
        }
    }

    private companion object {
        const val USER_AGENT =
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) " +
                "Chrome/120.0.0.0 Safari/537.36"
    }
}
