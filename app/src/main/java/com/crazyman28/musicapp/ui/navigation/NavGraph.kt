package com.crazyman28.musicapp.ui.navigation

import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.consumeWindowInsets
import androidx.compose.foundation.layout.padding
import androidx.compose.runtime.Composable
import androidx.compose.ui.Modifier
import androidx.navigation.NavHostController
import androidx.navigation.NavType
import androidx.navigation.compose.NavHost
import androidx.navigation.compose.composable
import androidx.navigation.compose.rememberNavController
import androidx.navigation.navArgument
import com.crazyman28.musicapp.ui.ask.AskScreen
import com.crazyman28.musicapp.ui.candidates.CandidatePickerScreen
import com.crazyman28.musicapp.ui.library.LibraryScreen
import com.crazyman28.musicapp.ui.playlist.PlaylistDetailScreen
import com.crazyman28.musicapp.ui.settings.SettingsScreen

@Composable
fun MusicAppNavGraph(
    navController: NavHostController = rememberNavController(),
    innerPadding: PaddingValues = PaddingValues(),
) {
    NavHost(
        navController = navController,
        startDestination = Destination.Library.route,
        modifier = Modifier
            .padding(innerPadding)
            .consumeWindowInsets(innerPadding),
    ) {
        composable(Destination.Library.route) {
            LibraryScreen(
                onOpenPlaylist = { id -> navController.navigate(Destination.PlaylistDetail.routeFor(id)) },
                onAskForSong = { navController.navigate(Destination.Ask.route) },
            )
        }
        composable(Destination.Ask.route) {
            AskScreen(
                onCandidatesReady = { navController.navigate(Destination.CandidatePicker.route) },
                onOpenSettings = { navController.navigate(Destination.Settings.route) },
            )
        }
        composable(Destination.CandidatePicker.route) {
            CandidatePickerScreen(
                onDownloadStarted = { navController.popBackStack(Destination.Library.route, inclusive = false) },
            )
        }
        composable(
            route = Destination.PlaylistDetail.route,
            arguments = listOf(navArgument(Destination.PlaylistDetail.ARG_PLAYLIST_ID) { type = NavType.LongType }),
        ) {
            PlaylistDetailScreen(onBack = { navController.popBackStack() })
        }
        composable(Destination.Settings.route) {
            SettingsScreen()
        }
    }
}
