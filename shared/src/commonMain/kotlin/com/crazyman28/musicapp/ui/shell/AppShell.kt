package com.crazyman28.musicapp.ui.shell

import androidx.compose.animation.AnimatedVisibility
import androidx.compose.animation.core.tween
import androidx.compose.animation.expandVertically
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.animation.shrinkVertically
import androidx.compose.animation.slideInVertically
import androidx.compose.animation.slideOutVertically
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxScope
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.WindowInsets
import androidx.compose.foundation.layout.asPaddingValues
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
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
import androidx.compose.ui.draw.clipToBounds
import androidx.compose.ui.unit.dp
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import androidx.navigation.NavDestination.Companion.hierarchy
import androidx.navigation.NavGraph.Companion.findStartDestination
import androidx.navigation.NavHostController
import androidx.navigation.compose.currentBackStackEntryAsState
import androidx.navigation.compose.rememberNavController
import com.crazyman28.musicapp.data.settings.AppPreferences
import com.crazyman28.musicapp.playback.PlaybackUiState
import com.crazyman28.musicapp.ui.common.LocalNotificationPermission
import com.crazyman28.musicapp.ui.common.rememberImeVisible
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
import org.koin.compose.viewmodel.koinViewModel

/**
 * Root layout: screens draw edge-to-edge underneath a floating bottom chrome (mini-player + nav
 * bar). The full player slides up over everything.
 *
 * The desktop app passes [desktop]; a window in the expanded width class then gets the PC layout
 * instead (sidebar, persistent player bar, queue panel - see [WideShell]). Android passes nothing,
 * so phones and tablets keep this layout unchanged.
 */
@OptIn(ExperimentalLayoutApi::class)
@Composable
fun AppShell(
    appPreferences: AppPreferences,
    modelsScreen: (@Composable (onBack: () -> Unit) -> Unit)? = null,
    /** Desktop only: the "host sync on this computer" section of the Sync screen. */
    syncHostSection: (@Composable () -> Unit)? = null,
    /** Desktop only: what the PC layout needs. */
    desktop: DesktopShellOptions? = null,
) {
    val navController = rememberNavController()
    val playerViewModel: PlayerViewModel = koinViewModel()
    val playback by playerViewModel.state.collectAsStateWithLifecycle()
    var playerExpanded by rememberSaveable { mutableStateOf(false) }
    val snackbarHost = remember { SnackbarHostState() }
    val searchFocus = remember { SearchFocusSignal() }

    val navigator = remember(navController) { ShellNavigator(navController) { playerExpanded = true } }

    // Ask for notification permission once, on first launch (download progress lives there).
    val notifications = rememberNotificationPermission(appPreferences)
    LaunchedEffect(Unit) {
        if (!appPreferences.notificationPermissionAsked) notifications.requestIfNeeded()
    }

    // Ctrl+F on the desktop: open Search, then focus its field once it is on screen.
    val searchRequests = desktop?.searchRequests
    if (searchRequests != null) {
        LaunchedEffect(searchRequests) {
            var last = searchRequests.value
            searchRequests.collect { request ->
                if (request == last) return@collect
                last = request
                playerExpanded = false
                searchFocus.request()
                navigator.openSearch()
            }
        }
    }

    val messages = desktop?.messages
    if (messages != null) {
        LaunchedEffect(messages) { messages.collect { snackbarHost.showSnackbar(it) } }
    }

    CompositionLocalProvider(
        LocalAppNavigator provides navigator,
        LocalSnackbarHost provides snackbarHost,
        LocalNotificationPermission provides notifications,
        LocalSearchFocusSignal provides searchFocus,
    ) {
        AdaptiveShellLayout(
            wideEnabled = desktop != null,
            wide = {
                WideShell(
                    navController = navController,
                    playerViewModel = playerViewModel,
                    playback = playback,
                    playerExpanded = playerExpanded,
                    onPlayerExpandedChange = { playerExpanded = it },
                    snackbarHost = snackbarHost,
                    modelsScreen = modelsScreen,
                    syncHostSection = syncHostSection,
                    desktop = desktop ?: DesktopShellOptions(),
                )
            },
            compact = {
                CompactShell(
                    navController = navController,
                    playerViewModel = playerViewModel,
                    playback = playback,
                    playerExpanded = playerExpanded,
                    onPlayerExpandedChange = { playerExpanded = it },
                    snackbarHost = snackbarHost,
                    modelsScreen = modelsScreen,
                    syncHostSection = syncHostSection,
                )
            },
        )
        desktop?.overlay?.invoke()
    }
}

/** The phone layout: floating mini player and bottom navigation over edge-to-edge screens. */
@Composable
private fun CompactShell(
    navController: NavHostController,
    playerViewModel: PlayerViewModel,
    playback: PlaybackUiState,
    playerExpanded: Boolean,
    onPlayerExpandedChange: (Boolean) -> Unit,
    snackbarHost: SnackbarHostState,
    modelsScreen: (@Composable (onBack: () -> Unit) -> Unit)?,
    syncHostSection: (@Composable () -> Unit)?,
) {
    val backStackEntry by navController.currentBackStackEntryAsState()
    val destination = backStackEntry?.destination
    val selectedTabRoute = TopLevelTabs.firstOrNull { tab -> destination?.hierarchy?.any { it.route == tab.route } == true }?.route
    val imeVisible = rememberImeVisible()
    val showNav = selectedTabRoute != null && !imeVisible
    val showMini = (playback.hasMedia || playback.errorMessage != null) && !imeVisible

    val systemNav = WindowInsets.navigationBars.asPaddingValues().calculateBottomPadding()
    val chromePadding = (if (showNav) Sizes.navBarHeight + systemNav else systemNav) +
        (if (showMini) Sizes.miniPlayerHeight + Spacing.md else 0.dp)

    CompositionLocalProvider(LocalBottomChromePadding provides chromePadding) {
        Box(Modifier.fillMaxSize().background(MusicTheme.colors.background)) {
            MusicAppNavGraph(navController = navController, modelsScreen = modelsScreen, syncHostSection = syncHostSection)

            Column(Modifier.align(Alignment.BottomCenter).fillMaxWidth()) {
                ShellSnackbarHost(snackbarHost, Modifier.align(Alignment.CenterHorizontally))
                AnimatedVisibility(
                    visible = showMini && !playerExpanded,
                    enter = slideInVertically(tween(300)) { it } + fadeIn(),
                    exit = slideOutVertically(tween(250)) { it } + fadeOut(),
                ) {
                    MiniPlayer(
                        state = playback,
                        onExpand = { onPlayerExpandedChange(true) },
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

            FullPlayer(visible = playerExpanded && playback.hasMedia, onCollapse = { onPlayerExpandedChange(false) })
        }
    }
}

/**
 * The PC layout: a sidebar instead of the bottom bar, the screen in the middle (with the queue as
 * a side panel when open) and a full-width player bar along the bottom that is always there while
 * something is loaded. Nothing floats over the content, so screens need no bottom padding.
 */
@Composable
private fun WideShell(
    navController: NavHostController,
    playerViewModel: PlayerViewModel,
    playback: PlaybackUiState,
    playerExpanded: Boolean,
    onPlayerExpandedChange: (Boolean) -> Unit,
    snackbarHost: SnackbarHostState,
    modelsScreen: (@Composable (onBack: () -> Unit) -> Unit)?,
    syncHostSection: (@Composable () -> Unit)?,
    desktop: DesktopShellOptions,
) {
    val backStackEntry by navController.currentBackStackEntryAsState()
    val destination = backStackEntry?.destination
    val selectedTabRoute = TopLevelTabs.firstOrNull { tab -> destination?.hierarchy?.any { it.route == tab.route } == true }?.route
    val showBar = playback.hasMedia || playback.errorMessage != null
    var queueOpen by rememberSaveable { mutableStateOf(false) }
    val volume = desktop.volume?.volume?.collectAsStateWithLifecycle()

    CompositionLocalProvider(
        LocalBottomChromePadding provides 0.dp,
        LocalWindowWidthClass provides WindowWidthClass.EXPANDED,
    ) {
        Box(Modifier.fillMaxSize().background(MusicTheme.colors.background)) {
            Column(Modifier.fillMaxSize()) {
                Row(Modifier.weight(1f).fillMaxWidth()) {
                    SideNavigation(
                        selectedRoute = selectedTabRoute,
                        onSelect = { tab -> navController.navigateToTab(tab.baseRoute) },
                        onOpenSync = { navController.navigate(Destination.Sync.route) { launchSingleTop = true } },
                        onToggleMiniPlayer = desktop.onToggleMiniPlayer,
                    )
                    // Clipped because header glows (accentGlow) deliberately paint past their bounds;
                    // on a phone that is off-screen, here it would bleed over the sidebar.
                    BoxWithConstraints(Modifier.weight(1f).fillMaxHeight().clipToBounds()) {
                        CompositionLocalProvider(LocalShellContentWidth provides maxWidth) {
                            MusicAppNavGraph(navController = navController, modelsScreen = modelsScreen, syncHostSection = syncHostSection)
                        }
                        ShellSnackbarHost(snackbarHost, Modifier.align(Alignment.BottomCenter))
                    }
                    if (queueOpen && playback.queue.isNotEmpty()) {
                        QueuePanel(
                            state = playback,
                            onPlayIndex = playerViewModel::skipToQueueIndex,
                            onRemoveIndex = playerViewModel::removeFromQueue,
                            onClose = { queueOpen = false },
                        )
                    }
                }
                AnimatedVisibility(
                    visible = showBar,
                    enter = expandVertically(tween(250)) + fadeIn(),
                    exit = shrinkVertically(tween(200)) + fadeOut(),
                ) {
                    DesktopPlayerBar(
                        state = playback,
                        volume = volume?.value,
                        onTogglePlay = playerViewModel::togglePlayPause,
                        onNext = playerViewModel::skipNext,
                        onPrevious = playerViewModel::skipPrevious,
                        onSeek = playerViewModel::seekTo,
                        onVolumeChange = { desktop.volume?.setVolume(it) },
                        onToggleShuffle = playerViewModel::toggleShuffle,
                        onCycleRepeat = playerViewModel::cycleRepeat,
                        onToggleQueue = { queueOpen = !queueOpen },
                        onExpand = { onPlayerExpandedChange(true) },
                        onToggleMiniPlayer = desktop.onToggleMiniPlayer,
                        queueOpen = queueOpen,
                    )
                }
            }
            FullPlayer(visible = playerExpanded && playback.hasMedia, onCollapse = { onPlayerExpandedChange(false) })
        }
    }
}

@Composable
private fun ShellSnackbarHost(snackbarHost: SnackbarHostState, modifier: Modifier) {
    SnackbarHost(
        hostState = snackbarHost,
        modifier = modifier.widthIn(max = 560.dp),
    ) { data ->
        Snackbar(
            modifier = Modifier.padding(horizontal = Spacing.md, vertical = Spacing.sm),
            shape = Shapes.input,
            containerColor = MusicTheme.colors.surfaceHighest,
            contentColor = MusicTheme.colors.textHigh,
        ) { Text(data.visuals.message) }
    }
}

@Composable
private fun BoxScope.FullPlayer(visible: Boolean, onCollapse: () -> Unit) {
    AnimatedVisibility(
        visible = visible,
        enter = slideInVertically(tween(380, easing = Motion.emphasizedDecelerate)) { it } + fadeIn(tween(200)),
        exit = slideOutVertically(tween(300, easing = Motion.emphasizedAccelerate)) { it } + fadeOut(tween(300)),
    ) {
        NowPlayingScreen(onCollapse = onCollapse)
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
