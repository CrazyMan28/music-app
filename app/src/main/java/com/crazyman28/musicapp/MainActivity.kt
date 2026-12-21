package com.crazyman28.musicapp

import android.graphics.Color
import android.os.Bundle
import androidx.activity.ComponentActivity
import androidx.activity.SystemBarStyle
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.getValue
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import com.crazyman28.musicapp.data.settings.AppPreferences
import com.crazyman28.musicapp.presence.NativeDiscordBridge
import com.crazyman28.musicapp.ui.models.ModelsScreen
import com.crazyman28.musicapp.ui.shell.AppShell
import com.crazyman28.musicapp.ui.theme.AccentOption
import com.crazyman28.musicapp.ui.theme.MusicAppTheme
import com.crazyman28.musicapp.ui.theme.isDarkTheme
import org.koin.android.ext.android.inject

class MainActivity : ComponentActivity() {

    private val appPreferences: AppPreferences by inject()

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        NativeDiscordBridge.attachActivity(this) // Discord's sign-in opens from here; no-op without the SDK
        setContent {
            val accent by appPreferences.accent.collectAsStateWithLifecycle()
            val themeMode by appPreferences.themeMode.collectAsStateWithLifecycle()
            val dark = themeMode.isDarkTheme()
            // Transparent bars with content drawn edge-to-edge; the bar icons follow the theme.
            DisposableEffect(dark) {
                val style = if (dark) SystemBarStyle.dark(Color.TRANSPARENT) else SystemBarStyle.light(Color.TRANSPARENT, Color.TRANSPARENT)
                enableEdgeToEdge(statusBarStyle = style, navigationBarStyle = style)
                onDispose {}
            }
            MusicAppTheme(accent = AccentOption.fromName(accent), darkTheme = dark) {
                AppShell(appPreferences, modelsScreen = { onBack -> ModelsScreen(onBack) })
            }
        }
    }
}
