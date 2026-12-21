package com.crazyman28.musicapp.data.localai

import android.content.Context
import android.content.pm.ServiceInfo
import android.os.Build
import android.util.Log
import androidx.work.CoroutineWorker
import androidx.work.ForegroundInfo
import androidx.work.WorkerParameters
import androidx.work.workDataOf
import com.crazyman28.musicapp.data.download.DownloadNotifications
import com.crazyman28.musicapp.data.settings.AppPreferences
import java.io.File
import java.io.IOException
import kotlin.coroutines.cancellation.CancellationException
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext

/**
 * Downloads a model bundle (hundreds of MB to a few GB) into app storage with [ModelFileDownloader]:
 * bytes go to a `.part` file and resume with an HTTP Range request, so a dropped connection or a
 * WorkManager retry doesn't start over, and a file of the wrong size is never installed.
 */
class ModelDownloadWorker(
    appContext: Context,
    workerParams: WorkerParameters,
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
        val expected = inputData.getLong(KEY_EXPECTED_BYTES, 0L)
        try {
            runCatching { setForeground(foregroundInfo(0)) }
                .onFailure { if (it is CancellationException) throw it; Log.w(LOG_TAG, "Couldn't go foreground", it) }

            if (expected > 0 && expected - part.length() + LocalModelRepository.FREE_SPACE_MARGIN > dir.usableSpace) {
                return@withContext fail("Not enough free space - $modelName needs ${formatBytes(expected)}.")
            }

            // Resumes from the .part file and checks the finished size before renaming it into place.
            download(url, target, expected)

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
            val retryable = t is IOException || (t is ModelDownloadException && t.retryable)
            if (retryable && runAttemptCount < MAX_RETRIES) Result.retry()
            else fail(ModelFileDownloader.describe(t))
        }
    }

    private suspend fun download(url: String, target: File, expected: Long) {
        var lastPercent = -1
        ModelFileDownloader().download(url, target, expected) { written, total ->
            setProgress(workDataOf(KEY_BYTES to written, KEY_TOTAL to total))
            val percent = if (total > 0) ((written * 100) / total).toInt() else 0
            if (percent != lastPercent) {
                lastPercent = percent
                runCatching { setForeground(foregroundInfo(percent)) }
                    .onFailure { if (it is CancellationException) throw it }
            }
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
        const val PART_SUFFIX = ModelFileDownloader.PART_SUFFIX
        private const val MAX_RETRIES = 3
    }
}
