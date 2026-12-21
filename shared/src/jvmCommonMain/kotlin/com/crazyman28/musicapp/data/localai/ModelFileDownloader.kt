package com.crazyman28.musicapp.data.localai

import com.crazyman28.musicapp.data.network.AppHttpClient
import java.io.File
import java.io.FileOutputStream
import java.io.IOException
import java.net.UnknownHostException
import java.util.concurrent.TimeUnit
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.awaitCancellation
import kotlinx.coroutines.coroutineScope
import kotlinx.coroutines.currentCoroutineContext
import kotlinx.coroutines.ensureActive
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import okhttp3.Call
import okhttp3.OkHttpClient
import okhttp3.Request

/**
 * A download that can't succeed as asked (wrong link, sign-in needed, wrong size). [retryable] is
 * false when trying again won't help; plain [IOException]s from the network are always worth a retry.
 */
class ModelDownloadException(message: String, val retryable: Boolean = false) : Exception(message)

/**
 * Downloads a model file (hundreds of MB to a few GB). Bytes go to `<target>.part` and resume with
 * an HTTP Range request, so a dropped connection, an app restart or a retry doesn't start over.
 * The finished file is checked against the catalog size before it is renamed into place.
 * Cancelling the coroutine aborts the transfer at once and keeps the `.part` file; callers that
 * mean "throw it away" delete it.
 */
open class ModelFileDownloader(
    baseClient: OkHttpClient = AppHttpClient.instance,
) {
    private val client: OkHttpClient = baseClient.newBuilder()
        .readTimeout(2, TimeUnit.MINUTES)
        // Logging interceptors buffer nothing at BASIC, but skip them for multi-GB bodies anyway.
        .apply { interceptors().clear() }
        .build()

    /**
     * Downloads [url] to [target]. [expectedBytes] <= 0 means the size is unknown and not checked.
     * [onProgress] gets (bytes so far, total or 0 if unknown) every couple of MB and at the end.
     */
    open suspend fun download(
        url: String,
        target: File,
        expectedBytes: Long,
        onProgress: suspend (bytes: Long, total: Long) -> Unit = { _, _ -> },
    ) = withContext(Dispatchers.IO) {
        target.parentFile?.mkdirs()
        val part = File(target.path + PART_SUFFIX)
        val existing = part.length()
        val request = Request.Builder().url(url)
            .apply { if (existing > 0) header("Range", "bytes=$existing-") }
            .build()
        val call = client.newCall(request)
        coroutineScope {
            // Blocking reads don't notice cancellation; cancelling the call makes them throw at once.
            val watcher = launch { try { awaitCancellation() } finally { call.cancel() } }
            try {
                transfer(call, part, existing, expectedBytes, onProgress)
            } catch (e: IOException) {
                currentCoroutineContext().ensureActive() // a cancelled call surfaces as IOException("Canceled")
                throw e
            } finally {
                watcher.cancel()
            }
        }
        val written = part.length()
        ModelFiles.sizeProblem(target.name, written, expectedBytes)?.let {
            part.delete() // a wrong file must not be resumed
            throw ModelDownloadException(it, retryable = true)
        }
        target.delete()
        if (!part.renameTo(target)) throw ModelDownloadException("Couldn't save the model file.")
        onProgress(written, written)
    }

    private suspend fun transfer(
        call: Call,
        part: File,
        existing: Long,
        expectedBytes: Long,
        onProgress: suspend (Long, Long) -> Unit,
    ) {
        call.execute().use { response ->
            if (response.code == 416 && existing > 0) return // the partial file is already complete
            if (!response.isSuccessful) {
                throw ModelDownloadException(
                    when (response.code) {
                        401, 403 -> "This model needs a sign-in to download (HTTP ${response.code}). Download it in a browser and use Import."
                        404 -> "Model file not found (HTTP 404)."
                        else -> "Server error (HTTP ${response.code})."
                    },
                    retryable = response.code >= 500,
                )
            }
            val resumed = response.code == 206
            val startAt = if (resumed) existing else 0L
            val total = response.body.contentLength().takeIf { it > 0 }?.plus(startAt)
                ?: expectedBytes.coerceAtLeast(0L)
            var written = startAt
            var lastReport = -REPORT_EVERY_BYTES // report the first bytes at once: the UI shows the download started
            FileOutputStream(part, resumed).use { out ->
                response.body.byteStream().use { input ->
                    val buffer = ByteArray(256 * 1024)
                    while (true) {
                        currentCoroutineContext().ensureActive()
                        val read = input.read(buffer)
                        if (read == -1) break
                        out.write(buffer, 0, read)
                        written += read
                        if (written - lastReport >= REPORT_EVERY_BYTES) {
                            lastReport = written
                            onProgress(written, total)
                        }
                    }
                }
            }
            if (total > 0 && written < total) throw IOException("Connection closed early ($written of $total bytes)")
        }
    }

    companion object {
        const val PART_SUFFIX = ".part"
        private const val REPORT_EVERY_BYTES = 2L * 1024 * 1024

        /** What to show for a failed download: our own messages as they are, network errors in plain words. */
        fun describe(t: Throwable): String = when (t) {
            is ModelDownloadException -> t.message.orEmpty()
            is UnknownHostException -> "No internet connection (couldn't reach ${t.message ?: "the server"}). Connect and try again."
            is IOException -> "The download was interrupted (${t.message ?: t.javaClass.simpleName}). Try again - it picks up where it stopped."
            else -> t.message ?: t.javaClass.simpleName
        }
    }
}
