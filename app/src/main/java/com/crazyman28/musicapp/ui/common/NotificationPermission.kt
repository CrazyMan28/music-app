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
import androidx.compose.runtime.Stable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.runtime.staticCompositionLocalOf
import androidx.compose.ui.platform.LocalContext
import androidx.core.content.ContextCompat
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.compose.LifecycleEventEffect
import com.crazyman28.musicapp.data.settings.AppPreferences

/**
 * Notification permission (Android 13+) as UI state. Downloads show progress in a notification,
 * so we ask on first launch, again right before a download if it's still off (at most once per
 * session), and Settings can fix it later - via the dialog when Android still allows asking,
 * otherwise by opening the system notification settings.
 */
@Stable
class NotificationPermissionState internal constructor(
    private val context: Context,
    private val prefs: AppPreferences,
) {
    var granted by mutableStateOf(isGranted(context))
        internal set

    internal var launch: () -> Unit = {}
    private var askedThisSession = false

    /** True when the system dialog can still be shown (never asked, or asked once and denied). */
    val canAskInApp: Boolean
        get() {
            if (Build.VERSION.SDK_INT < Build.VERSION_CODES.TIRAMISU) return false
            val activity = context.findActivity() ?: return false
            return !prefs.notificationPermissionAsked ||
                activity.shouldShowRequestPermissionRationale(Manifest.permission.POST_NOTIFICATIONS)
        }

    /** Shows the system dialog if permission is missing and we haven't already asked this session. */
    fun requestIfNeeded() {
        if (granted || askedThisSession || !canAskInApp) return
        request()
    }

    /** From Settings: ask in-app when possible, otherwise open the system notification settings. */
    fun fix() {
        if (granted) return
        if (canAskInApp) request() else openSystemSettings()
    }

    fun openSystemSettings() {
        val intent = Intent(Settings.ACTION_APP_NOTIFICATION_SETTINGS)
            .putExtra(Settings.EXTRA_APP_PACKAGE, context.packageName)
            .addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)
        runCatching { context.startActivity(intent) }
    }

    internal fun refresh() {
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
fun rememberNotificationPermission(prefs: AppPreferences): NotificationPermissionState {
    val context = LocalContext.current
    val state = remember(context) { NotificationPermissionState(context, prefs) }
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

/** Provided by the app shell so any screen can ask before starting a download. */
val LocalNotificationPermission = staticCompositionLocalOf<NotificationPermissionState?> { null }

private tailrec fun Context.findActivity(): Activity? = when (this) {
    is Activity -> this
    is ContextWrapper -> baseContext.findActivity()
    else -> null
}
