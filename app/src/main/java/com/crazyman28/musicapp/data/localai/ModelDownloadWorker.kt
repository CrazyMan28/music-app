package com.crazyman28.musicapp.data.localai

import android.content.Context
import android.content.pm.ServiceInfo
import android.os.Build
import android.util.Log
import androidx.hilt.work.HiltWorker
import androidx.work.CoroutineWorker
import androidx.work.ForegroundInfo
import androidx.work.WorkerParameters
import androidx.work.workDataOf
import com.crazyman28.musicapp.data.download.DownloadNotifications
import com.crazyman28.musicapp.data.network.AppHttpClient
import com.crazyman28.musicapp.data.settings.AppPreferences
import dagger.assisted.Assisted
import dagger.assisted.AssistedInject
import java.io.File
import java.io.FileOutputStream
import java.io.IOException
import java.util.concurrent.TimeUnit
import kotlin.coroutines.cancellation.CancellationException
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.currentCoroutineContext
import kotlinx.coroutines.ensureActive
import kotlinx.coroutines.withContext
import okhttp3.Request

/**
 * Downloads a model bundle (hundreds of MB to a few GB) into app storage. Bytes go to a `.part`
 * file and resume with an HTTP Range request, so a dropped connection or a WorkManager retry
 * doesn't start over.
 */
@HiltWorker
class ModelDownloadWorker @AssistedInject constructor(
    @Assisted appContext: Context,
    @Assisted workerParams: WorkerParameters,
    private val notifications: DownloadNotifications,
    private val repository: LocalModelRepository,
    private val appPreferences: AppPreferences,
) : CoroutineWorker(appContext, workerParams) {

    private val modelName get() = inputData.getString(KEY_NAME) ?: "AI model"

    override suspend fun getForegroundInfo(): ForegroundInfo = foregroundInfo(0)

    override suspend fun doWork(): Result = withContext(Dispatchers.IO) {
        val id = inputData.getString(KEY_ID)
        val url = inputData.getString(KEY_URL)
        val fileName = inputData.getString(KEY_FILE_NAME)
        if (id == null || url == null || fileName == null) return@withContext fail("Missing download details.")

        val dir = repository.modelsDir
        val target = File(dir, fileName)
        val part = File(dir, fileName + PART_SUFFIX)
        try {
            runCatching { setForeground(foregroundInfo(0)) }
                .onFailure { if (it is CancellationException) throw it; Log.w(LOG_TAG, "Couldn't go foreground", it) }

            val expected = inputData.getLong(KEY_EXPECTED_BYTES, 0L)
            if (expected > 0 && expected - part.length() + LocalModelRepository.FREE_SPACE_MARGIN > dir.usableSpace) {
                return@withContext fail("Not enough free space - $modelName needs ${formatBytes(expected)}.")
            }

            download(url, part)
            target.delete()
            if (!part.renameTo(target)) return@withContext fail("Couldn't save the model file.")

            inputData.getString(KEY_META)?.let { File(dir, fileName + LocalModelRepository.META_SUFFIX).writeText(it) }
            repository.refresh()
            // First model in: make it the one the AI tab uses.
            if (appPreferences.activeLocalModel.value == null) appPreferences.setActiveLocalModel(id)
            Log.i(LOG_TAG, "Downloaded model $id (${target.length()} bytes)")
            Result.success()
        } catch (t: Throwable) {
            if (t is CancellationException) throw t
            Log.e(LOG_TAG, "Model download $id failed", t)
            // Network hiccups: retry a few times, resuming from the partial file.
            if (t is IOException && runAttemptCount < MAX_RETRIES) Result.retry()
            else fail(t.message ?: t.javaClass.simpleName)
        }
    }

    private suspend fun download(url: String, part: File) {
        val existing = part.length()
        val request = Request.Builder().url(url)
            .apply { if (existing > 0) header("Range", "bytes=$existing-") }
            .build()
        val client = AppHttpClient.instance.newBuilder()
            .readTimeout(2, TimeUnit.MINUTES)
            // Logging interceptors buffer nothing at BASIC, but skip them for multi-GB bodies anyway.
            .apply { interceptors().clear() }
            .build()
        client.newCall(request).execute().use { response ->
            if (response.code == 416 && existing > 0) return // already complete
            if (!response.isSuccessful) {
                throw IllegalStateException(
                    when (response.code) {
                        401, 403 -> "This model needs a sign-in to download (HTTP ${response.code}). Download it in a browser and use Import."
                        404 -> "Model file not found (HTTP 404)."
                        else -> "Server error (HTTP ${response.code})."
                    },
                )
            }
            val resumed = response.code == 206
            val body = response.body ?: throw IOException("Empty response")
            val startAt = if (resumed) existing else 0L
            val total = body.contentLength().takeIf { it > 0 }?.plus(startAt) ?: 0L

            var written = startAt
            var lastReport = 0L
            var lastPercent = -1
            FileOutputStream(part, resumed).use { out ->
                body.byteStream().use { input ->
                    val buffer = ByteArray(256 * 1024)
                    while (true) {
                        currentCoroutineContext().ensureActive()
                        val read = input.read(buffer)
                        if (read == -1) break
                        out.write(buffer, 0, read)
                        written += read
                        if (written - lastReport >= REPORT_EVERY_BYTES) {
                            lastReport = written
                            setProgress(workDataOf(KEY_BYTES to written, KEY_TOTAL to total))
                            val percent = if (total > 0) ((written * 100) / total).toInt() else 0
                            if (percent != lastPercent) {
                                lastPercent = percent
                                runCatching { setForeground(foregroundInfo(percent)) }
                                    .onFailure { if (it is CancellationException) throw it }
                            }
                        }
                    }
                }
            }
            if (total > 0 && written < total) throw IOException("Connection closed early ($written of $total bytes)")
        }
    }

    private fun fail(message: String) = Result.failure(workDataOf(KEY_ERROR to message))

    private fun foregroundInfo(percent: Int): ForegroundInfo {
        val notification = notifications.buildModelNotification(modelName, percent)
        return if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q) {
            ForegroundInfo(DownloadNotifications.MODEL_NOTIFICATION_ID, notification, ServiceInfo.FOREGROUND_SERVICE_TYPE_DATA_SYNC)
        } else {
            ForegroundInfo(DownloadNotifications.MODEL_NOTIFICATION_ID, notification)
        }
    }

    companion object {
        private const val LOG_TAG = "ModelDownloadWorker"
        const val TAG = "model_download"
        const val KEY_ID = "id"
        const val KEY_URL = "url"
        const val KEY_FILE_NAME = "file_name"
        const val KEY_NAME = "name"
        const val KEY_META = "meta"
        const val KEY_EXPECTED_BYTES = "expected_bytes"
        const val KEY_BYTES = "bytes"
        const val KEY_TOTAL = "total"
        const val KEY_ERROR = "error"
        const val PART_SUFFIX = ".part"
        private const val MAX_RETRIES = 3
        private const val REPORT_EVERY_BYTES = 2L * 1024 * 1024
    }
}
