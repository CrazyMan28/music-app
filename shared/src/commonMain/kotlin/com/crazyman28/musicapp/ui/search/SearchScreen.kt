package com.crazyman28.musicapp.ui.search

import androidx.compose.animation.core.tween
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.animation.slideInVertically
import androidx.compose.foundation.ExperimentalFoundationApi
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.statusBarsPadding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.itemsIndexed
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.lazy.rememberLazyListState
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.rounded.ArrowForward
import androidx.compose.material.icons.automirrored.rounded.PlaylistAdd
import androidx.compose.material.icons.automirrored.rounded.TrendingUp
import androidx.compose.material.icons.rounded.AutoAwesome
import androidx.compose.material.icons.rounded.Bedtime
import androidx.compose.material.icons.rounded.Bolt
import androidx.compose.material.icons.rounded.Close
import androidx.compose.material.icons.rounded.CloudOff
import androidx.compose.material.icons.rounded.Compare
import androidx.compose.material.icons.rounded.DirectionsCar
import androidx.compose.material.icons.rounded.Download
import androidx.compose.material.icons.rounded.FitnessCenter
import androidx.compose.material.icons.rounded.Headphones
import androidx.compose.material.icons.rounded.History
import androidx.compose.material.icons.rounded.Refresh
import androidx.compose.material.icons.rounded.Mic
import androidx.compose.material.icons.rounded.Piano
import androidx.compose.material.icons.rounded.Search
import androidx.compose.material.icons.rounded.SearchOff
import androidx.compose.material.icons.rounded.Spa
import androidx.compose.material.icons.rounded.Whatshot
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.snapshotFlow
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.platform.LocalFocusManager
import androidx.compose.ui.platform.LocalSoftwareKeyboardController
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import org.koin.compose.viewmodel.koinViewModel
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import com.crazyman28.musicapp.data.db.SongEntity
import com.crazyman28.musicapp.ui.common.displayTitle
import com.crazyman28.musicapp.data.model.SongCandidate
import com.crazyman28.musicapp.data.ranking.JunkFilter
import com.crazyman28.musicapp.ui.common.DownloadActionButton
import com.crazyman28.musicapp.ui.common.LocalNotificationPermission
import com.crazyman28.musicapp.ui.common.SongActionsHost
import com.crazyman28.musicapp.ui.common.SongTitles
import com.crazyman28.musicapp.ui.common.SongActionsViewModel
import com.crazyman28.musicapp.ui.common.availabilityOf
import com.crazyman28.musicapp.ui.components.ActionSheet
import com.crazyman28.musicapp.ui.components.Artwork
import com.crazyman28.musicapp.ui.components.CircleIconButton
import com.crazyman28.musicapp.ui.components.EmptyState
import com.crazyman28.musicapp.ui.components.ErrorState
import com.crazyman28.musicapp.ui.components.PlaylistPickerSheet
import com.crazyman28.musicapp.ui.components.ProgressRing
import com.crazyman28.musicapp.ui.components.TonalButton
import com.crazyman28.musicapp.ui.components.SearchField
import com.crazyman28.musicapp.ui.components.SectionHeader
import com.crazyman28.musicapp.ui.components.SheetAction
import com.crazyman28.musicapp.ui.components.SkeletonList
import com.crazyman28.musicapp.ui.components.SongRow
import com.crazyman28.musicapp.ui.components.StatusBadge
import com.crazyman28.musicapp.ui.components.accentGlow
import com.crazyman28.musicapp.ui.components.formatDuration
import com.crazyman28.musicapp.ui.components.pressable
import com.crazyman28.musicapp.ui.shell.LocalAppNavigator
import com.crazyman28.musicapp.ui.shell.LocalBottomChromePadding
import com.crazyman28.musicapp.ui.shell.LocalSearchFocusSignal
import com.crazyman28.musicapp.ui.theme.MusicTheme
import com.crazyman28.musicapp.ui.theme.Shapes
import com.crazyman28.musicapp.ui.theme.Spacing
import kotlinx.coroutines.flow.distinctUntilChanged

// Queries target single tracks: a bare genre ("phonk") mostly returns long compilations.
private data class Genre(val label: String, val query: String, val icon: ImageVector, val from: Color, val to: Color)

private val Genres = listOf(
    Genre("Phonk", "phonk official audio", Icons.Rounded.DirectionsCar, Color(0xFF4C1D95), Color(0xFFDB2777)),
    Genre("Hip-Hop", "hip hop official audio", Icons.Rounded.Mic, Color(0xFF7C2D12), Color(0xFFF59E0B)),
    Genre("Pop hits", "pop official audio", Icons.Rounded.Whatshot, Color(0xFFBE185D), Color(0xFFFB7185)),
    Genre("Workout", "workout song official audio", Icons.Rounded.FitnessCenter, Color(0xFF991B1B), Color(0xFFF97316)),
    Genre("Lo-fi", "lofi song", Icons.Rounded.Headphones, Color(0xFF1E3A8A), Color(0xFF8B5CF6)),
    Genre("Chill", "chill song official audio", Icons.Rounded.Spa, Color(0xFF065F46), Color(0xFF14B8A6)),
    Genre("EDM", "edm official audio", Icons.Rounded.Bolt, Color(0xFF3730A3), Color(0xFF06B6D4)),
    Genre("Sleep", "calm piano song", Icons.Rounded.Bedtime, Color(0xFF1E1B4B), Color(0xFF6366F1)),
    Genre("Classical", "classical piano piece", Icons.Rounded.Piano, Color(0xFF44403C), Color(0xFFA8A29E)),
    Genre("Trending", "trending song official audio", Icons.AutoMirrored.Rounded.TrendingUp, Color(0xFF581C87), Color(0xFFC084FC)),
)

@OptIn(ExperimentalFoundationApi::class)
@Composable
fun SearchScreen(
    modifier: Modifier = Modifier,
    viewModel: SearchViewModel = koinViewModel(),
    songActionsViewModel: SongActionsViewModel = koinViewModel(),
) {
    val navigator = LocalAppNavigator.current
    val query by viewModel.query.collectAsStateWithLifecycle()
    val results by viewModel.results.collectAsStateWithLifecycle()
    val recents by viewModel.recentSearches.collectAsStateWithLifecycle()
    val libraryMatches by viewModel.libraryMatches.collectAsStateWithLifecycle()
    val songsByVideo by viewModel.songsByVideo.collectAsStateWithLifecycle()
    val downloadsByVideo by viewModel.downloadsByVideo.collectAsStateWithLifecycle()
    val playlists by viewModel.playlists.collectAsStateWithLifecycle()
    val keyboard = LocalSoftwareKeyboardController.current
    val focusManager = LocalFocusManager.current
    val focusRequester = remember { FocusRequester() }
    val listState = rememberLazyListState()
    val colors = MusicTheme.colors
    val notifications = LocalNotificationPermission.current

    var menuFor by remember { mutableStateOf<SongCandidate?>(null) }
    var playlistPickerFor by remember { mutableStateOf<SongCandidate?>(null) }
    var songActions by remember { mutableStateOf<SongEntity?>(null) }
    var autoFocused by rememberSaveable { mutableStateOf(false) }

    // Open straight into typing the first time the tab is visited with nothing searched yet.
    LaunchedEffect(Unit) {
        if (!autoFocused && query.isEmpty()) {
            autoFocused = true
            runCatching { focusRequester.requestFocus() }
        }
    }
    // Ctrl+F on the desktop asks for the field even when the tab was already open.
    val searchFocusSignal = LocalSearchFocusSignal.current
    if (searchFocusSignal != null) {
        val pendingFocus by searchFocusSignal.pending.collectAsStateWithLifecycle()
        LaunchedEffect(pendingFocus) {
            if (searchFocusSignal.consume()) runCatching { focusRequester.requestFocus() }
        }
    }
    // Hide the keyboard as soon as the user starts scrolling through results.
    LaunchedEffect(listState.isScrollInProgress) {
        if (listState.isScrollInProgress) {
            keyboard?.hide()
            focusManager.clearFocus()
        }
    }

    LaunchedEffect(listState) {
        // Re-evaluated whenever the list or the results change, so paging can't stall when a new
        // page still fits on screen.
        snapshotFlow {
            val info = listState.layoutInfo
            val last = info.visibleItemsInfo.lastOrNull()?.index ?: 0
            val nearEnd = info.totalItemsCount > 0 && last >= info.totalItemsCount - 4
            Triple(nearEnd, info.totalItemsCount, results)
        }.distinctUntilChanged().collect { (nearEnd, _, r) ->
            if (nearEnd && r is SearchResultsState.Results && r.canLoadMore && !r.loadingMore && !r.loadMoreError) viewModel.loadMore()
        }
    }

    fun submit(text: String = query) {
        keyboard?.hide()
        focusManager.clearFocus()
        viewModel.search(text)
    }

    LazyColumn(
        state = listState,
        modifier = modifier.fillMaxSize(),
        contentPadding = PaddingValues(bottom = LocalBottomChromePadding.current + Spacing.xl),
    ) {
        item(key = "title") {
            Box(Modifier.fillMaxWidth().accentGlow(colors.accentGlow.copy(alpha = 0.22f), centerFraction = Offset(0.1f, 0f), radiusFraction = 1.1f)) {
                Text(
                    "Search",
                    style = MaterialTheme.typography.displaySmall,
                    color = colors.textHigh,
                    modifier = Modifier.statusBarsPadding().padding(start = Spacing.gutter, top = Spacing.lg, bottom = Spacing.sm),
                )
            }
        }
        stickyHeader(key = "field") {
            Box(Modifier.fillMaxWidth().background(colors.background).padding(horizontal = Spacing.gutter, vertical = Spacing.sm)) {
                SearchField(
                    value = query,
                    onValueChange = viewModel::onQueryChange,
                    onSearch = { submit() },
                    placeholder = "Songs, artists, genres…",
                    focusRequester = focusRequester,
                )
            }
        }

        val state = results
        when {
            // Typing, not yet submitted: instant library matches + "search for" row.
            state is SearchResultsState.Idle && query.isNotBlank() -> {
                item(key = "search-for") {
                    SearchForRow(query = query, onClick = { submit() })
                }
                libraryMatchesSection(libraryMatches, onPlay = viewModel::play, onMore = { songActions = it })
                item(key = "ask-ai-typing") {
                    AskAiCard(query = query, onClick = { navigator.openAi(query) }, modifier = Modifier.padding(top = Spacing.lg))
                }
            }
            state is SearchResultsState.Idle -> {
                item(key = "ask-ai") { AskAiCard(query = null, onClick = { navigator.openAi() }, modifier = Modifier.padding(top = Spacing.sm)) }
                if (recents.isNotEmpty()) {
                    item(key = "recents-header") {
                        SectionHeader(title = "Recent searches", actionLabel = "Clear", onAction = viewModel::clearRecents, modifier = Modifier.animateItem())
                    }
                    items(recents, key = { "recent-$it" }) { recent ->
                        RecentRow(
                            text = recent,
                            onClick = { submit(recent) },
                            onRemove = { viewModel.removeRecent(recent) },
                            modifier = Modifier.animateItem(),
                        )
                    }
                }
                item(key = "browse-header") { SectionHeader(title = "Browse", subtitle = "Jump into a genre or mood") }
                item(key = "genres") { GenreGrid(onPick = { submit(it.query) }) }
            }
            state is SearchResultsState.Loading -> item(key = "loading") { SkeletonList(count = 7, modifier = Modifier.padding(top = Spacing.sm)) }
            state is SearchResultsState.Empty -> item(key = "empty") {
                EmptyState(
                    icon = Icons.Rounded.SearchOff,
                    title = "No results for “${state.query}”",
                    message = "Check the spelling, try fewer words, or describe it to the AI instead.",
                    actionLabel = "Ask AI",
                    actionIcon = Icons.Rounded.AutoAwesome,
                    onAction = { navigator.openAi(state.query) },
                )
            }
            state is SearchResultsState.Error -> item(key = "error") {
                ErrorState(
                    title = if (state.offline) "You're offline" else "Search failed",
                    message = if (state.offline) "Connect to the internet to search. Songs you've downloaded still play offline." else state.message,
                    icon = if (state.offline) Icons.Rounded.CloudOff else Icons.Rounded.SearchOff,
                    onRetry = viewModel::retry,
                )
            }
            state is SearchResultsState.Results -> {
                libraryMatchesSection(libraryMatches, onPlay = viewModel::play, onMore = { songActions = it })
                item(key = "results-header") {
                    SectionHeader(title = "Songs", subtitle = "Results for “${state.query}”")
                }
                itemsIndexed(state.candidates, key = { _, c -> "r-${c.videoId}" }) { index, candidate ->
                    val availability = availabilityOf(candidate.videoId, songsByVideo, downloadsByVideo)
                    AppearOnce(index = index) {
                        val artist = SearchViewModel.cleanArtist(candidate.channelName)
                        SongRow(
                            title = SongTitles.clean(candidate.title, artist),
                            subtitle = artist.ifBlank { "Unknown artist" },
                            artworkUrl = candidate.thumbnailUrl,
                            meta = candidate.durationSec?.let { formatDuration(it * 1000) },
                            onClick = { menuFor = candidate },
                            onLongClick = { menuFor = candidate },
                            onClickLabel = "More options",
                        ) {
                            if (JunkFilter.isLikelyCompilation(candidate)) {
                                // Honest labelling: this downloads as one long track, not separate songs.
                                StatusBadge("Mix", colors.warning)
                                Spacer(Modifier.width(Spacing.xs))
                            }
                            DownloadActionButton(
                                availability = availability,
                                title = candidate.title,
                                onDownload = { notifications?.requestIfNeeded(); viewModel.download(candidate) },
                                onPlay = viewModel::play,
                                onCancel = viewModel::cancel,
                                onRetry = { notifications?.requestIfNeeded(); viewModel.retryDownload(it) },
                            )
                        }
                    }
                }
                item(key = "results-footer") {
                    LoadMoreFooter(
                        loading = state.loadingMore,
                        failed = state.loadMoreError,
                        canLoadMore = state.canLoadMore,
                        onRetry = viewModel::loadMore,
                    )
                }
                item(key = "results-ai") {
                    AskAiCard(query = state.query, onClick = { navigator.openAi(state.query) }, modifier = Modifier.padding(top = Spacing.xl))
                }
            }
        }
    }

    menuFor?.let { candidate ->
        val artist = SearchViewModel.cleanArtist(candidate.channelName)
        ActionSheet(
            title = candidate.title,
            subtitle = artist.ifBlank { null },
            artworkUrl = candidate.thumbnailUrl,
            actions = listOf(
                SheetAction("Download to library", Icons.Rounded.Download) { notifications?.requestIfNeeded(); viewModel.download(candidate) },
                SheetAction("Download to playlist…", Icons.AutoMirrored.Rounded.PlaylistAdd) { playlistPickerFor = candidate },
                SheetAction("Compare other versions", Icons.Rounded.Compare) {
                    viewModel.compareVersions(candidate)
                    navigator.openCandidatePicker()
                },
                SheetAction("Find similar with AI", Icons.Rounded.AutoAwesome) {
                    navigator.openAi("Songs similar to ${candidate.title}${if (artist.isNotBlank()) " by $artist" else ""}")
                },
            ),
            onDismiss = { menuFor = null },
        )
    }
    playlistPickerFor?.let { candidate ->
        PlaylistPickerSheet(
            title = "Download to playlist",
            playlists = playlists,
            onPick = { notifications?.requestIfNeeded(); viewModel.download(candidate, it.id) },
            onCreateAndPick = { notifications?.requestIfNeeded(); viewModel.downloadToNewPlaylist(candidate, it) },
            onDismiss = { playlistPickerFor = null },
        )
    }
    SongActionsHost(
        viewModel = songActionsViewModel,
        song = songActions,
        onDismiss = { songActions = null },
    )
}

private fun androidx.compose.foundation.lazy.LazyListScope.libraryMatchesSection(
    matches: List<SongEntity>,
    onPlay: (SongEntity) -> Unit,
    onMore: (SongEntity) -> Unit,
) {
    if (matches.isEmpty()) return
    item(key = "lib-header") { SectionHeader(title = "In your library", modifier = Modifier.animateItem()) }
    items(matches, key = { "lib-${it.id}" }) { song ->
        SongRow(
            title = song.displayTitle,
            subtitle = song.artist.ifBlank { "Unknown artist" },
            artworkUrl = song.thumbnailUrl,
            onClick = { onPlay(song) },
            onLongClick = { onMore(song) },
            onMoreClick = { onMore(song) },
            modifier = Modifier.animateItem(),
        )
    }
}

/** Staggered fade/slide-in for freshly loaded results (only on first appearance). */
@Composable
private fun AppearOnce(index: Int, content: @Composable () -> Unit) {
    var visible by rememberSaveable { mutableStateOf(false) }
    LaunchedEffect(Unit) { visible = true }
    androidx.compose.animation.AnimatedVisibility(
        visible = visible,
        enter = fadeIn(tween(260, delayMillis = (index.coerceAtMost(8)) * 35)) +
            slideInVertically(tween(300, delayMillis = (index.coerceAtMost(8)) * 35)) { it / 4 },
    ) { content() }
}

/** End-of-results row: spinner while paging, retry on failure, a quiet note when exhausted. */
@Composable
private fun LoadMoreFooter(loading: Boolean, failed: Boolean, canLoadMore: Boolean, onRetry: () -> Unit) {
    val colors = MusicTheme.colors
    Box(Modifier.fillMaxWidth().heightIn(min = 64.dp).padding(horizontal = Spacing.gutter), contentAlignment = Alignment.Center) {
        when {
            loading -> Row(verticalAlignment = Alignment.CenterVertically) {
                ProgressRing(progress = null, size = 20.dp, strokeWidth = 2.dp)
                Spacer(Modifier.width(Spacing.md))
                Text("Loading more songs…", style = MaterialTheme.typography.bodyMedium, color = colors.textMedium)
            }
            failed -> TonalButton(text = "Couldn't load more · Retry", icon = Icons.Rounded.Refresh, onClick = onRetry)
            !canLoadMore -> Text("That's everything for this search", style = MaterialTheme.typography.bodySmall, color = colors.textLow)
            else -> Spacer(Modifier.height(1.dp))
        }
    }
}

@Composable
private fun SearchForRow(query: String, onClick: () -> Unit) {
    val colors = MusicTheme.colors
    Row(
        Modifier.fillMaxWidth().heightIn(min = 56.dp).pressable(onClick = onClick).padding(horizontal = Spacing.gutter),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Box(Modifier.size(44.dp).clip(Shapes.pill).background(colors.surfaceRaised), contentAlignment = Alignment.Center) {
            Icon(Icons.Rounded.Search, contentDescription = null, tint = colors.accentSecondary)
        }
        Spacer(Modifier.width(Spacing.md))
        Text(
            "Search for “$query”",
            style = MaterialTheme.typography.titleMedium,
            color = colors.textHigh,
            maxLines = 1,
            overflow = TextOverflow.Ellipsis,
            modifier = Modifier.weight(1f),
        )
        Icon(Icons.AutoMirrored.Rounded.ArrowForward, contentDescription = null, tint = colors.textLow)
    }
}

@Composable
private fun RecentRow(text: String, onClick: () -> Unit, onRemove: () -> Unit, modifier: Modifier = Modifier) {
    val colors = MusicTheme.colors
    Row(
        modifier.fillMaxWidth().heightIn(min = 52.dp).pressable(onClick = onClick).padding(start = Spacing.gutter, end = Spacing.xs),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Icon(Icons.Rounded.History, contentDescription = null, tint = colors.textLow, modifier = Modifier.size(20.dp))
        Spacer(Modifier.width(Spacing.lg))
        Text(text, style = MaterialTheme.typography.bodyLarge, color = colors.textHigh, maxLines = 1, overflow = TextOverflow.Ellipsis, modifier = Modifier.weight(1f))
        CircleIconButton(Icons.Rounded.Close, "Remove “$text” from recent searches", onClick = onRemove, tint = colors.textLow, iconSize = 18.dp)
    }
}

/**
 * Signature AI entry point inside Search: a glowing gradient card rather than a text link. When
 * a query is present it offers to hand that exact text to the AI.
 */
@Composable
fun AskAiCard(query: String?, onClick: () -> Unit, modifier: Modifier = Modifier) {
    val colors = MusicTheme.colors
    Row(
        modifier
            .padding(horizontal = Spacing.gutter)
            .fillMaxWidth()
            .clip(Shapes.card)
            .background(Brush.linearGradient(listOf(colors.accent.copy(alpha = 0.32f), colors.accentSecondary.copy(alpha = 0.12f), colors.surface)))
            .pressable(onClick = onClick, pressedScale = 0.98f, onClickLabel = "Open AI discovery")
            .padding(Spacing.lg),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Box(Modifier.size(44.dp).clip(Shapes.pill).background(colors.accentGradient), contentAlignment = Alignment.Center) {
            Icon(Icons.Rounded.AutoAwesome, contentDescription = null, tint = MusicTheme.colors.onAccent, modifier = Modifier.size(22.dp))
        }
        Spacer(Modifier.width(Spacing.md))
        Column(Modifier.weight(1f)) {
            Text(
                if (query.isNullOrBlank()) "Describe a vibe instead" else "Not quite it? Ask AI",
                style = MaterialTheme.typography.titleSmall,
                color = colors.textHigh,
            )
            Text(
                if (query.isNullOrBlank()) "“aggressive phonk for a car edit”, “sad songs like…”" else "Let AI find songs for “$query”",
                style = MaterialTheme.typography.bodySmall,
                color = colors.textMedium,
                maxLines = 2,
                overflow = TextOverflow.Ellipsis,
            )
        }
        Icon(Icons.AutoMirrored.Rounded.ArrowForward, contentDescription = null, tint = colors.textMedium)
    }
}

@Composable
private fun GenreGrid(onPick: (Genre) -> Unit) {
    BoxWithConstraints(Modifier.fillMaxWidth().padding(horizontal = Spacing.gutter)) {
        val columns = (maxWidth / 170.dp).toInt().coerceIn(2, 5)
        Column(verticalArrangement = Arrangement.spacedBy(Spacing.md)) {
            Genres.chunked(columns).forEach { row ->
                Row(horizontalArrangement = Arrangement.spacedBy(Spacing.md)) {
                    row.forEach { genre -> GenreTile(genre, Modifier.weight(1f), onClick = { onPick(genre) }) }
                    repeat(columns - row.size) { Spacer(Modifier.weight(1f)) }
                }
            }
        }
    }
}

@Composable
private fun GenreTile(genre: Genre, modifier: Modifier, onClick: () -> Unit) {
    Box(
        modifier
            .height(96.dp)
            .clip(Shapes.card)
            .background(Brush.linearGradient(listOf(genre.from, genre.to)))
            .pressable(onClick = onClick, pressedScale = 0.95f, onClickLabel = "Browse ${genre.label}")
            .padding(Spacing.md),
    ) {
        Text(genre.label, style = MaterialTheme.typography.titleMedium, color = MusicTheme.colors.onMedia, modifier = Modifier.align(Alignment.TopStart))
        Icon(
            genre.icon,
            contentDescription = null,
            tint = MusicTheme.colors.onMedia.copy(alpha = 0.85f),
            modifier = Modifier
                .align(Alignment.BottomEnd)
                .size(40.dp)
                .graphicsLayer { rotationZ = 18f; translationX = 10f; translationY = 8f },
        )
    }
}

