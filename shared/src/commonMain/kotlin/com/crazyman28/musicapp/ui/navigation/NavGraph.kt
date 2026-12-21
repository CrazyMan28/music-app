package com.crazyman28.musicapp.ui.navigation

import androidx.compose.animation.AnimatedContentTransitionScope
import androidx.compose.animation.EnterTransition
import androidx.compose.animation.ExitTransition
import androidx.compose.animation.core.tween
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.animation.scaleIn
import androidx.compose.animation.slideInHorizontally
import androidx.compose.animation.slideOutHorizontally
import androidx.compose.runtime.Composable
import androidx.navigation.NavBackStackEntry
import androidx.navigation.NavHostController
import androidx.navigation.NavType
import androidx.navigation.compose.NavHost
import androidx.navigation.compose.composable
import androidx.navigation.compose.rememberNavController
import androidx.navigation.navArgument
import com.crazyman28.musicapp.data.ai.onDeviceAiSupported
import com.crazyman28.musicapp.ui.aichat.AiChatListScreen
import com.crazyman28.musicapp.ui.aichat.AiChatScreen
import com.crazyman28.musicapp.ui.artist.ArtistScreen
import com.crazyman28.musicapp.ui.ask.AskScreen
import com.crazyman28.musicapp.ui.candidates.CandidatePickerScreen
import com.crazyman28.musicapp.ui.library.LibraryScreen
import com.crazyman28.musicapp.ui.models.ModelsScreen
import com.crazyman28.musicapp.ui.playlist.PlaylistDetailScreen
import com.crazyman28.musicapp.ui.search.SearchScreen
import com.crazyman28.musicapp.ui.settings.SettingsScreen
import com.crazyman28.musicapp.ui.sync.SyncScreen
import com.crazyman28.musicapp.ui.theme.Motion

private typealias Enter = AnimatedContentTransitionScope<NavBackStackEntry>.() -> EnterTransition
private typealias Exit = AnimatedContentTransitionScope<NavBackStackEntry>.() -> ExitTransition

// Top-level tabs: quick "fade through" with a hint of scale.
private val tabEnter: Enter = { fadeIn(tween(Motion.medium, delayMillis = 60)) + scaleIn(tween(Motion.medium, delayMillis = 60), initialScale = 0.98f) }
private val tabExit: Exit = { fadeOut(tween(Motion.fast)) }

// Detail screens: shared-axis horizontal push.
private val pushEnter: Enter = { slideInHorizontally(tween(Motion.medium, easing = Motion.emphasized)) { it / 5 } + fadeIn(tween(Motion.medium)) }
private val pushExit: Exit = { slideOutHorizontally(tween(Motion.medium, easing = Motion.emphasized)) { -it / 10 } + fadeOut(tween(Motion.fast)) }
private val popEnter: Enter = { slideInHorizontally(tween(Motion.medium, easing = Motion.emphasized)) { -it / 10 } + fadeIn(tween(Motion.medium)) }
private val popExit: Exit = { slideOutHorizontally(tween(Motion.medium, easing = Motion.emphasized)) { it / 5 } + fadeOut(tween(Motion.fast)) }

@Composable
fun MusicAppNavGraph(
    navController: NavHostController = rememberNavController(),
    syncHostSection: (@Composable () -> Unit)? = null,
) {
    NavHost(
        navController = navController,
        startDestination = Destination.Library.route,
        enterTransition = tabEnter,
        exitTransition = tabExit,
        popEnterTransition = tabEnter,
        popExitTransition = tabExit,
    ) {
        composable(Destination.Library.route) {
            LibraryScreen()
        }
        composable(
            route = Destination.Search.route,
            arguments = listOf(navArgument(Destination.Search.ARG_QUERY) { type = NavType.StringType; nullable = true; defaultValue = null }),
        ) {
            SearchScreen()
        }
        composable(Destination.AiChatList.route) {
            AiChatListScreen()
        }
        composable(
            route = Destination.AiChat.route,
            arguments = listOf(
                navArgument(Destination.AiChat.ARG_CHAT_ID) { type = NavType.LongType },
                navArgument(Destination.AiChat.ARG_PROMPT) { type = NavType.StringType; nullable = true; defaultValue = null },
            ),
            enterTransition = pushEnter, exitTransition = pushExit, popEnterTransition = popEnter, popExitTransition = popExit,
        ) {
            AiChatScreen(onBack = { navController.popBackStack() })
        }
        composable(
            route = Destination.Ask.route,
            arguments = listOf(navArgument(Destination.Ask.ARG_PROMPT) { type = NavType.StringType; nullable = true; defaultValue = null }),
            enterTransition = pushEnter, exitTransition = pushExit, popEnterTransition = popEnter, popExitTransition = popExit,
        ) {
            AskScreen(
                onCandidatesReady = { navController.navigate(Destination.CandidatePicker.route) },
                onBack = { navController.popBackStack() },
            )
        }
        composable(
            Destination.CandidatePicker.route,
            enterTransition = pushEnter, exitTransition = pushExit, popEnterTransition = popEnter, popExitTransition = popExit,
        ) {
            CandidatePickerScreen(
                onBack = { navController.popBackStack() },
                onDownloadStarted = {
                    if (!navController.popBackStack(Destination.Library.route, inclusive = false)) {
                        navController.navigate(Destination.Library.route)
                    }
                },
            )
        }
        composable(
            route = Destination.PlaylistDetail.route,
            arguments = listOf(navArgument(Destination.PlaylistDetail.ARG_PLAYLIST_ID) { type = NavType.LongType }),
            enterTransition = pushEnter, exitTransition = pushExit, popEnterTransition = popEnter, popExitTransition = popExit,
        ) {
            PlaylistDetailScreen(onBack = { navController.popBackStack() })
        }
        composable(
            route = Destination.Artist.route,
            arguments = listOf(navArgument(Destination.Artist.ARG_NAME) { type = NavType.StringType }),
            enterTransition = pushEnter, exitTransition = pushExit, popEnterTransition = popEnter, popExitTransition = popExit,
        ) {
            ArtistScreen(onBack = { navController.popBackStack() })
        }
        composable(Destination.Settings.route) {
            SettingsScreen()
        }
        composable(
            Destination.Sync.route,
            enterTransition = pushEnter, exitTransition = pushExit, popEnterTransition = popEnter, popExitTransition = popExit,
        ) {
            SyncScreen(onBack = { navController.popBackStack() }, hostSection = syncHostSection)
        }
        // The shared Models screen wherever on-device AI runs: phones and computers alike.
        if (onDeviceAiSupported()) {
            composable(
                Destination.Models.route,
                enterTransition = pushEnter, exitTransition = pushExit, popEnterTransition = popEnter, popExitTransition = popExit,
            ) {
                ModelsScreen(onBack = { navController.popBackStack() })
            }
        }
    }
}
