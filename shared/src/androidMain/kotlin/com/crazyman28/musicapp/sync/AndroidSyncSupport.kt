package com.crazyman28.musicapp.sync

import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.content.Context
import android.content.pm.ServiceInfo
import android.net.ConnectivityManager
import android.os.Build
import android.util.Log
import androidx.core.app.NotificationCompat
import androidx.work.Constraints
import androidx.work.CoroutineWorker
import androidx.work.ExistingPeriodicWorkPolicy
import androidx.work.ForegroundInfo
import androidx.work.NetworkType
import androidx.work.PeriodicWorkRequestBuilder
import androidx.work.WorkManager
import androidx.work.WorkerParameters
import com.crazyman28.musicapp.data.settings.AppPreferences
import java.io.File
import java.util.concurrent.TimeUnit
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.flow.combine
import kotlinx.coroutines.launch

/** Audio goes to the app's own external files folder, the same place downloads from YouTube go. */
class AndroidMusicLibraryPaths(private val context: Context) : MusicLibraryPaths {
    override fun musicDir(): File = File(context.getExternalFilesDir(null) ?: context.filesDir, "music").apply { mkdirs() }
}

/** Metered means mobile data or a hotspot. When Android cannot say, assume metered: the cautious answer for a data plan. */
class AndroidNetworkPolicy(context: Context) : NetworkPolicy {
    private val connectivity = context.getSystemService(ConnectivityManager::class.java)

    override fun isMetered(): Boolean = runCatching { connectivity?.isActiveNetworkMetered }.getOrNull() ?: true
}

class SyncNotifications(private val context: Context) {
    init {
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.O) {
            val channel = NotificationChannel(CHANNEL_ID, "Library sync", NotificationManager.IMPORTANCE_LOW).apply {
                description = "Shown while songs are copied between your devices"
            }
            context.getSystemService(NotificationManager::class.java)?.createNotificationChannel(channel)
        }
    }

    fun buildProgress(text: String): Notification =
        NotificationCompat.Builder(context, CHANNEL_ID)
            .setContentTitle("Syncing your library")
            .setContentText(text)
            .setSmallIcon(android.R.drawable.stat_notify_sync)
            .setOngoing(true)
            .setOnlyAlertOnce(true)
            .setProgress(0, 0, true)
            .setPriority(NotificationCompat.PRIORITY_LOW)
            .build()

    companion object {
        const val CHANNEL_ID = "sync"
        const val NOTIFICATION_ID = 4204
    }
}

/**
 * Runs a sync pass while the app is closed. The foreground notification only appears while audio is
 * actually moving: a quick check for changes should not put an icon in the status bar.
 */
class SyncWorker(
    appContext: Context,
    params: WorkerParameters,
    private val engine: SyncEngine,
    private val notifications: SyncNotifications,
) : CoroutineWorker(appContext, params) {

    override suspend fun getForegroundInfo(): ForegroundInfo = foregroundInfo("Checking for changes")

    override suspend fun doWork(): Result {
        if (!engine.isConnected) return Result.success()
        var promoted = false
        val watcher = CoroutineScope(coroutineContext).launch {
            engine.state.collect { state ->
                val phase = state.phase
                val moving = state.running && phase != null && (phase.startsWith("Downloading") || phase.startsWith("Uploading"))
                if (moving) {
                    try {
                        setForeground(foregroundInfo(phase.orEmpty()))
                        promoted = true
                    } catch (t: Throwable) {
                        if (t is kotlin.coroutines.cancellation.CancellationException) throw t
                        // Android 12+ may refuse to start a foreground service from the background; keep going without it.
                        if (!promoted) Log.w(TAG, "Couldn't show sync progress as foreground work", t)
                    }
                }
            }
        }
        return try {
            when (engine.runOnce()) {
                is SyncOutcome.Success, SyncOutcome.NotConnected -> Result.success()
                // Away from home or the host is asleep: WorkManager's backoff retries, then the next period tries again.
                is SyncOutcome.Offline, is SyncOutcome.Failed -> if (runAttemptCount < MAX_RETRIES) Result.retry() else Result.success()
                // Nothing a retry can fix; the Sync screen tells the user.
                SyncOutcome.Revoked -> Result.failure()
            }
        } finally {
            watcher.cancel()
        }
    }

    private fun foregroundInfo(text: String): ForegroundInfo {
        val notification = notifications.buildProgress(text)
        return if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q) {
            ForegroundInfo(SyncNotifications.NOTIFICATION_ID, notification, ServiceInfo.FOREGROUND_SERVICE_TYPE_DATA_SYNC)
        } else {
            ForegroundInfo(SyncNotifications.NOTIFICATION_ID, notification)
        }
    }

    companion object {
        private const val TAG = "SyncWorker"
        private const val MAX_RETRIES = 3
    }
}

/**
 * Keeps one periodic background pass scheduled while this device is paired and automatic sync is on,
 * and cancels it otherwise. Wi-Fi-only is the engine's rule for audio, so the job itself only needs any network.
 */
class SyncScheduler(
    private val workManager: WorkManager,
    private val engine: SyncEngine,
    private val preferences: AppPreferences,
    private val scope: CoroutineScope,
) {
    fun start() {
        scope.launch {
            combine(engine.connectionState, preferences.syncAuto) { connection, auto -> connection != null && auto }
                .collect { wanted -> if (wanted) schedule() else workManager.cancelUniqueWork(PERIODIC_WORK) }
        }
    }

    private fun schedule() {
        val request = PeriodicWorkRequestBuilder<SyncWorker>(PERIOD_MINUTES, TimeUnit.MINUTES)
            .setConstraints(Constraints.Builder().setRequiredNetworkType(NetworkType.CONNECTED).build())
            .build()
        // KEEP: re-running start() on every app launch must not push the next run back.
        workManager.enqueueUniquePeriodicWork(PERIODIC_WORK, ExistingPeriodicWorkPolicy.KEEP, request)
    }

    companion object {
        const val PERIODIC_WORK = "sync_periodic"
        private const val PERIOD_MINUTES = 30L
    }
}
