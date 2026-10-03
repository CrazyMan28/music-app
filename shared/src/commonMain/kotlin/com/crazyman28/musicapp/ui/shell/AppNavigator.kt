package com.crazyman28.musicapp.ui.shell

import androidx.compose.material3.SnackbarHostState
import androidx.compose.runtime.staticCompositionLocalOf
import androidx.compose.ui.unit.dp

/**
 * App-wide navigation entry points, provided by the shell so deeply nested UI (song action
 * sheets, result cards) can navigate without threading lambdas through every screen.
 */
interface AppNavigator {
    fun openPlaylist(id: Long)
    fun openArtist(name: String)
    fun openSearch(query: String? = null)
    fun openAi(prompt: String? = null)
    fun openAiChat(chatId: Long, prompt: String? = null)
    fun openAiDiscover(prompt: String? = null)
    fun openCandidatePicker()
    fun openSettings()
    fun openModels()
    fun openSync()
    fun openPlayer()
    fun back()
}

val LocalAppNavigator = staticCompositionLocalOf<AppNavigator> { error("AppNavigator not provided") }

/** Snackbar host shared by every screen (confirmations like "Added to Gym"). */
val LocalSnackbarHost = staticCompositionLocalOf { SnackbarHostState() }

/**
 * Height of the bottom chrome (mini-player + nav bar + system nav inset) that floats over screen
 * content. Scrollable screens add this to their bottom content padding.
 */
val LocalBottomChromePadding = staticCompositionLocalOf { 0.dp }

