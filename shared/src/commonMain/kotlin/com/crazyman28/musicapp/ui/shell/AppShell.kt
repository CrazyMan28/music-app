package com.crazyman28.musicapp.ui.shell

import androidx.compose.animation.AnimatedVisibility
import androidx.compose.animation.core.tween
import androidx.compose.animation.expandVertically
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.animation.shrinkVertically
import androidx.compose.animation.slideInVertically
import androidx.compose.animation.slideOutVertically
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.WindowInsets
import androidx.compose.foundation.layout.asPaddingValues
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import com.crazyman28.musicapp.ui.common.rememberImeVisible
import androidx.compose.foundation.layout.navigationBars
import androidx.compose.foundation.layout.navigationBarsPadding
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.widthIn
import androidx.compose.material3.Snackbar
import androidx.compose.material3.SnackbarHost
import androidx.compose.material3.SnackbarHostState
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.unit.dp
import org.koin.compose.viewmodel.koinViewModel
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import androidx.navigation.NavDestination.Companion.hierarchy
import androidx.navigation.NavGraph.Companion.findStartDestination
import androidx.navigation.NavHostController
import androidx.navigation.compose.currentBackStackEntryAsState
import androidx.navigation.compose.rememberNavController
import com.crazyman28.musicapp.data.settings.AppPreferences
import com.crazyman28.musicapp.ui.common.LocalNotificationPermission
import com.crazyman28.musicapp.ui.common.rememberNotificationPermission
import com.crazyman28.musicapp.ui.navigation.Destination
import com.crazyman28.musicapp.ui.navigation.MusicAppNavGraph
import com.crazyman28.musicapp.ui.nowplaying.MiniPlayer
import com.crazyman28.musicapp.ui.nowplaying.NowPlayingScreen
import com.crazyman28.musicapp.ui.nowplaying.PlayerViewModel
import com.crazyman28.musicapp.ui.theme.Motion
import com.crazyman28.musicapp.ui.theme.MusicTheme
import com.crazyman28.musicapp.ui.theme.Shapes
import com.crazyman28.musicapp.ui.theme.Sizes
import com.crazyman28.musicapp.ui.theme.Spacing

/**
 * Root layout: screens draw edge-to-edge underneath a floating bottom chrome (mini-player + nav
 * bar). The full player slides up over everything.
 */
@OptIn(ExperimentalLayoutApi::class)
@Composable
fun AppShell(
    appPreferences: AppPreferences,
    modelsScreen: (@Composable (onBack: () -> Unit) -> Unit)? = null,
    /** Desktop only: the "host sync on this computer" section of the Sync screen. */
    syncHostSection: (@Composable () -> Unit)? = null,
) {
    val navController = rememberNavController()
    val playerViewModel: PlayerViewModel = koinViewModel()
    val playback by playerViewModel.state.collectAsStateWithLifecycle()
    var playerExpanded by rememberSaveable { mutableStateOf(false) }
    val snackbarHost = remember { SnackbarHostState() }

    val backStackEntry by navController.currentBackStackEntryAsState()
    val destination = backStackEntry?.destination
    val selectedTabRoute = TopLevelTabs.firstOrNull { tab -> destination?.hierarchy?.any { it.route == tab.route } == true }?.route
    val imeVisible = rememberImeVisible()
    val showNav = selectedTabRoute != null && !imeVisible
    val showMini = (playback.hasMedia || playback.errorMessage != null) && !imeVisible

    val systemNav = WindowInsets.navigationBars.asPaddingValues().calculateBottomPadding()
    val chromePadding = (if (showNav) Sizes.navBarHeight + systemNav else systemNav) +
        (if (showMini) Sizes.miniPlayerHeight + Spacing.md else 0.dp)

    val navigator = remember(navController) { ShellNavigator(navController) { playerExpanded = true } }

    // Ask for notification permission once, on first launch (download progress lives there).
    val notifications = rememberNotificationPermission(appPreferences)
    LaunchedEffect(Unit) {
        if (!appPreferences.notificationPermissionAsked) notifications.requestIfNeeded()
    }

    CompositionLocalProvider(
        LocalAppNavigator provides navigator,
        LocalSnackbarHost provides snackbarHost,
        LocalBottomChromePadding provides chromePadding,
        LocalNotificationPermission provides notifications,
    ) {
        Box(Modifier.fillMaxSize().background(MusicTheme.colors.background)) {
            MusicAppNavGraph(navController = navController, modelsScreen = modelsScreen, syncHostSection = syncHostSection)

            Column(Modifier.align(Alignment.BottomCenter).fillMaxWidth()) {
                SnackbarHost(
                    hostState = snackbarHost,
                    modifier = Modifier.align(Alignment.CenterHorizontally).widthIn(max = 560.dp),
                ) { data ->
                    Snackbar(
                        modifier = Modifier.padding(horizontal = Spacing.md, vertical = Spacing.sm),
                        shape = Shapes.input,
                        containerColor = MusicTheme.colors.surfaceHighest,
                        contentColor = MusicTheme.colors.textHigh,
                    ) { Text(data.visuals.message) }
                }
                AnimatedVisibility(
                    visible = showMini && !playerExpanded,
                    enter = slideInVertically(tween(300)) { it } + fadeIn(),
                    exit = slideOutVertically(tween(250)) { it } + fadeOut(),
                ) {
                    MiniPlayer(
                        state = playback,
                        onExpand = { playerExpanded = true },
                        onTogglePlay = playerViewModel::togglePlayPause,
                        onNext = playerViewModel::skipNext,
                        onPrevious = playerViewModel::skipPrevious,
                        modifier = Modifier.padding(bottom = if (showNav) Spacing.xs else Spacing.sm),
                    )
                }
                AnimatedVisibility(
                    visible = showNav,
                    enter = expandVertically(tween(250)) + fadeIn(),
                    exit = shrinkVertically(tween(200)) + fadeOut(),
                ) {
                    BottomNavBar(
                        selectedRoute = selectedTabRoute,
                        onSelect = { tab -> navController.navigateToTab(tab.baseRoute) },
                    )
                }
                // Detail screens hide the nav bar; keep the mini-player above the system nav bar.
                if (!showNav && showMini && !playerExpanded) {
                    Spacer(Modifier.navigationBarsPadding())
                }
            }

            AnimatedVisibility(
                visible = playerExpanded && playback.hasMedia,
                enter = slideInVertically(tween(380, easing = Motion.emphasizedDecelerate)) { it } + fadeIn(tween(200)),
                exit = slideOutVertically(tween(300, easing = Motion.emphasizedAccelerate)) { it } + fadeOut(tween(300)),
            ) {
                NowPlayingScreen(onCollapse = { playerExpanded = false })
            }
        }
    }
}

private fun NavHostController.navigateToTab(route: String) {
    navigate(route) {
        popUpTo(graph.findStartDestination().id) { saveState = true }
        launchSingleTop = true
        restoreState = true
    }
}

private class ShellNavigator(
    private val navController: NavHostController,
    private val expandPlayer: () -> Unit,
) : AppNavigator {
    override fun openPlaylist(id: Long) = navController.navigate(Destination.PlaylistDetail.routeFor(id))
    override fun openArtist(name: String) = navController.navigate(Destination.Artist.routeFor(name))
    override fun openSearch(query: String?) {
        if (query.isNullOrBlank()) navController.navigateToTab(Destination.Search.BASE)
        else navController.navigate(Destination.Search.routeFor(query)) {
            popUpTo(navController.graph.findStartDestination().id) { saveState = false }
            launchSingleTop = true
        }
    }
    override fun openAi(prompt: String?) {
        // Discovery / identify still lives on Ask; the AI tab is the resumable library chat.
        navController.navigate(Destination.Ask.routeFor(prompt)) {
            launchSingleTop = true
        }
    }
    override fun openAiChat(chatId: Long, prompt: String?) {
        navController.navigate(Destination.AiChat.routeFor(chatId, prompt))
    }
    override fun openAiDiscover(prompt: String?) = openAi(prompt)
    override fun openCandidatePicker() = navController.navigate(Destination.CandidatePicker.route)
    override fun openSettings() = navController.navigateToTab(Destination.Settings.route)
    override fun openModels() = navController.navigate(Destination.Models.route)
    override fun openSync() = navController.navigate(Destination.Sync.route)
    override fun openPlayer() = expandPlayer()
    override fun back() {
        navController.popBackStack()
    }
}
