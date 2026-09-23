package com.crazyman28.musicapp.data.download

import android.app.NotificationChannel
import android.app.NotificationManager
import android.content.Context
import android.os.Build
import androidx.core.app.NotificationCompat
import dagger.hilt.android.qualifiers.ApplicationContext
import javax.inject.Inject
import javax.inject.Singleton

@Singleton
class DownloadNotifications @Inject constructor(
    @ApplicationContext private val context: Context,
) {
    init {
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.O) {
            val channel = NotificationChannel(
                CHANNEL_ID,
                "Song downloads",
                NotificationManager.IMPORTANCE_LOW,
            ).apply {
                description = "Progress for songs being downloaded"
            }
            val manager = context.getSystemService(NotificationManager::class.java)
            manager?.createNotificationChannel(channel)
        }
    }

    fun buildProgressNotification(title: String, progressPercent: Int): android.app.Notification =
        NotificationCompat.Builder(context, CHANNEL_ID)
            .setContentTitle("Downloading $title")
            .setSmallIcon(android.R.drawable.stat_sys_download)
            .setOngoing(true)
            .setProgress(100, progressPercent, progressPercent <= 0)
            .setPriority(NotificationCompat.PRIORITY_LOW)
            .build()

    fun buildImportNotification(matched: Int, total: Int): android.app.Notification =
        NotificationCompat.Builder(context, CHANNEL_ID)
            .setContentTitle("Importing from Spotify")
            .setContentText("Finding song $matched of $total")
            .setSmallIcon(android.R.drawable.stat_sys_download)
            .setOngoing(true)
            .setProgress(total.coerceAtLeast(1), matched, total <= 0)
            .setPriority(NotificationCompat.PRIORITY_LOW)
            .build()

    fun buildModelNotification(name: String, progressPercent: Int): android.app.Notification =
        NotificationCompat.Builder(context, CHANNEL_ID)
            .setContentTitle("Downloading AI model")
            .setContentText(if (progressPercent > 0) "$name · $progressPercent%" else name)
            .setSmallIcon(android.R.drawable.stat_sys_download)
            .setOngoing(true)
            .setOnlyAlertOnce(true)
            .setProgress(100, progressPercent, progressPercent <= 0)
            .setPriority(NotificationCompat.PRIORITY_LOW)
            .build()

    companion object {
        const val CHANNEL_ID = "downloads"
        const val NOTIFICATION_ID = 4201
        const val IMPORT_NOTIFICATION_ID = 4202
        const val MODEL_NOTIFICATION_ID = 4203
    }
}
