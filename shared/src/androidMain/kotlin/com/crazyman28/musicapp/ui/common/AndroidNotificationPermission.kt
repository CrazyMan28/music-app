package com.crazyman28.musicapp.ui.common

import android.Manifest
import android.app.Activity
import android.content.Context
import android.content.ContextWrapper
import android.content.Intent
import android.content.pm.PackageManager
import android.os.Build
import android.provider.Settings
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.platform.LocalContext
import androidx.core.content.ContextCompat
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.compose.LifecycleEventEffect
import com.crazyman28.musicapp.data.settings.AppPreferences

private class AndroidNotificationPermissionState(
    private val context: Context,
    private val prefs: AppPreferences,
) : NotificationPermissionState {
    override var granted by mutableStateOf(isGranted(context))

    internal var launch: () -> Unit = {}
    private var askedThisSession = false

    override val canAskInApp: Boolean
        get() {
            if (Build.VERSION.SDK_INT < Build.VERSION_CODES.TIRAMISU) return false
            val activity = context.findActivity() ?: return false
            return !prefs.notificationPermissionAsked ||
                activity.shouldShowRequestPermissionRationale(Manifest.permission.POST_NOTIFICATIONS)
        }

    override fun requestIfNeeded() {
        if (granted || askedThisSession || !canAskInApp) return
        request()
    }

    override fun fix() {
        if (granted) return
        if (canAskInApp) request() else openSystemSettings()
    }

    override fun openSystemSettings() {
        val intent = Intent(Settings.ACTION_APP_NOTIFICATION_SETTINGS)
            .putExtra(Settings.EXTRA_APP_PACKAGE, context.packageName)
            .addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)
        runCatching { context.startActivity(intent) }
    }

    fun refresh() {
        granted = isGranted(context)
    }

    private fun request() {
        askedThisSession = true
        prefs.notificationPermissionAsked = true
        launch()
    }

    companion object {
        fun isGranted(context: Context): Boolean =
            Build.VERSION.SDK_INT < Build.VERSION_CODES.TIRAMISU ||
                ContextCompat.checkSelfPermission(context, Manifest.permission.POST_NOTIFICATIONS) == PackageManager.PERMISSION_GRANTED
    }
}

@Composable
actual fun rememberNotificationPermission(prefs: AppPreferences): NotificationPermissionState {
    val context = LocalContext.current
    val state = remember(context) { AndroidNotificationPermissionState(context, prefs) }
    val launcher = rememberLauncherForActivityResult(ActivityResultContracts.RequestPermission()) { granted ->
        state.granted = granted
    }
    state.launch = {
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU) launcher.launch(Manifest.permission.POST_NOTIFICATIONS)
    }
    // Picks up changes made in system settings when the user comes back.
    LifecycleEventEffect(Lifecycle.Event.ON_RESUME) { state.refresh() }
    return state
}

private tailrec fun Context.findActivity(): Activity? = when (this) {
    is Activity -> this
    is ContextWrapper -> baseContext.findActivity()
    else -> null
}
