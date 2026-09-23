package com.crazyman28.musicapp

import android.graphics.Color
import android.os.Bundle
import androidx.activity.ComponentActivity
import androidx.activity.SystemBarStyle
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import androidx.compose.runtime.getValue
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import com.crazyman28.musicapp.data.settings.AppPreferences
import com.crazyman28.musicapp.ui.models.ModelsScreen
import com.crazyman28.musicapp.ui.shell.AppShell
import com.crazyman28.musicapp.ui.theme.AccentOption
import com.crazyman28.musicapp.ui.theme.MusicAppTheme
import org.koin.android.ext.android.inject

class MainActivity : ComponentActivity() {

    private val appPreferences: AppPreferences by inject()

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        // Dark-only UI: light system-bar icons over transparent bars, content drawn edge-to-edge.
        enableEdgeToEdge(
            statusBarStyle = SystemBarStyle.dark(Color.TRANSPARENT),
            navigationBarStyle = SystemBarStyle.dark(Color.TRANSPARENT),
        )
        setContent {
            val accent by appPreferences.accent.collectAsStateWithLifecycle()
            MusicAppTheme(accent = AccentOption.fromName(accent)) {
                AppShell(appPreferences, modelsScreen = { onBack -> ModelsScreen(onBack) })
            }
        }
    }
}
