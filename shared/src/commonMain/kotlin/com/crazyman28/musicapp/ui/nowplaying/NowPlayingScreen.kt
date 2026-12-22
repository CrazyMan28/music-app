package com.crazyman28.musicapp.ui.nowplaying

import com.crazyman28.musicapp.ui.common.PlatformBackHandler
import androidx.compose.animation.AnimatedContent
import kotlinx.coroutines.delay
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.semantics.liveRegion
import androidx.compose.ui.semantics.LiveRegionMode
import androidx.compose.ui.zIndex
import androidx.compose.foundation.layout.offset
import androidx.compose.animation.slideInVertically
import androidx.compose.animation.AnimatedVisibility
import androidx.compose.animation.animateColorAsState
import androidx.compose.animation.core.Animatable
import androidx.compose.animation.core.LinearEasing
import androidx.compose.animation.core.RepeatMode as AnimationRepeatMode
import androidx.compose.animation.core.animateFloat
import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.animation.core.infiniteRepeatable
import androidx.compose.animation.core.rememberInfiniteTransition
import androidx.compose.animation.core.spring
import androidx.compose.animation.core.tween
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.animation.scaleIn
import androidx.compose.animation.slideInHorizontally
import androidx.compose.animation.slideOutHorizontally
import androidx.compose.animation.togetherWith
import androidx.compose.foundation.background
import androidx.compose.foundation.basicMarquee
import androidx.compose.foundation.gestures.Orientation
import androidx.compose.foundation.gestures.draggable
import androidx.compose.foundation.gestures.rememberDraggableState
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.aspectRatio
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.navigationBarsPadding
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.statusBarsPadding
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.itemsIndexed
import androidx.compose.foundation.lazy.rememberLazyListState
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.rounded.QueueMusic
import androidx.compose.material.icons.rounded.Close
import androidx.compose.material.icons.rounded.DownloadDone
import androidx.compose.material.icons.rounded.ErrorOutline
import androidx.compose.material.icons.rounded.Favorite
import androidx.compose.material.icons.rounded.FavoriteBorder
import androidx.compose.material.icons.rounded.KeyboardArrowDown
import androidx.compose.material.icons.rounded.MoreHoriz
import androidx.compose.material.icons.rounded.Repeat
import androidx.compose.material.icons.rounded.RepeatOne
import androidx.compose.material.icons.rounded.Shuffle
import androidx.compose.material.icons.rounded.SkipNext
import androidx.compose.material.icons.rounded.SkipPrevious
import androidx.compose.material3.BottomSheetDefaults
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.ModalBottomSheet
import androidx.compose.material3.Text
import androidx.compose.material3.rememberModalBottomSheetState
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.draw.shadow
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.graphics.lerp
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.text.rememberTextMeasurer
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import org.koin.compose.viewmodel.koinViewModel
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import com.crazyman28.musicapp.playback.RepeatMode
import com.crazyman28.musicapp.data.db.SongEntity
import com.crazyman28.musicapp.ui.common.displayTitle
import com.crazyman28.musicapp.playback.PlaybackUiState
import com.crazyman28.musicapp.playback.SleepTimerState
import com.crazyman28.musicapp.ui.common.SongActionsHost
import com.crazyman28.musicapp.ui.common.SongActionsViewModel
import com.crazyman28.musicapp.ui.components.Artwork
import com.crazyman28.musicapp.ui.components.accentGlow
import com.crazyman28.musicapp.ui.components.fadingEdges
import com.crazyman28.musicapp.ui.components.CircleIconButton
import com.crazyman28.musicapp.ui.components.InfoBanner
import com.crazyman28.musicapp.ui.components.PlayPauseButton
import com.crazyman28.musicapp.ui.components.SeekBar
import com.crazyman28.musicapp.ui.components.SongRow
import com.crazyman28.musicapp.ui.components.StatusBadge
import com.crazyman28.musicapp.ui.components.formatDuration
import com.crazyman28.musicapp.ui.components.rememberArtworkColor
import com.crazyman28.musicapp.ui.theme.EyebrowStyle
import com.crazyman28.musicapp.ui.theme.MediaDarkTheme
import com.crazyman28.musicapp.ui.theme.MusicTheme
import com.crazyman28.musicapp.ui.theme.Shapes
import com.crazyman28.musicapp.ui.theme.Spacing
import kotlinx.coroutines.launch

/**
 * Full-screen player. Artwork-tinted animated backdrop, large artwork that breathes with
 * play/pause, and slides between tracks. Drag down (or back) to minimize.
 */
@Composable
fun NowPlayingScreen(
    onCollapse: () -> Unit,
    modifier: Modifier = Modifier,
    viewModel: PlayerViewModel = koinViewModel(),
    songActionsViewModel: SongActionsViewModel = koinViewModel(),
) {
    val state by viewModel.state.collectAsStateWithLifecycle()
    val liked by viewModel.isCurrentLiked.collectAsStateWithLifecycle()
    val artworkBackdrop by viewModel.artworkBackdrop.collectAsStateWithLifecycle()
    val sleepTimer by viewModel.sleepTimerState.collectAsStateWithLifecycle()
    var actionSong by remember { mutableStateOf<SongEntity?>(null) }

    PlatformBackHandler(onBack = onCollapse)

    // Collapse automatically if playback is stopped/cleared while expanded.
    LaunchedEffect(state.hasMedia) { if (!state.hasMedia) onCollapse() }

    NowPlayingContent(
        state = state,
        liked = liked,
        artworkBackdrop = artworkBackdrop,
        actions = PlayerActions(
            onCollapse = onCollapse,
            onMore = { actionSong = viewModel.currentSong() },
            onToggleLike = viewModel::toggleLike,
            onSeek = viewModel::seekTo,
            onShuffle = viewModel::toggleShuffle,
            onPrevious = viewModel::skipPrevious,
            onTogglePlay = viewModel::togglePlayPause,
            onNext = viewModel::skipNext,
            onRepeat = viewModel::cycleRepeat,
            onPlayQueueIndex = viewModel::skipToQueueIndex,
            onRemoveQueueIndex = viewModel::removeFromQueue,
            onSleepTimer = viewModel::setSleepTimer,
        ),
        modifier = modifier,
        sleepTimer = sleepTimer,
    )

    SongActionsHost(
        viewModel = songActionsViewModel,
        song = actionSong,
        onDismiss = { actionSong = null },
    )
}

/** Everything the player UI can ask for; lets [NowPlayingContent] stay stateless and previewable. */
class PlayerActions(
    val onCollapse: () -> Unit,
    val onMore: () -> Unit,
    val onToggleLike: () -> Unit,
    val onSeek: (Long) -> Unit,
    val onShuffle: () -> Unit,
    val onPrevious: () -> Unit,
    val onTogglePlay: () -> Unit,
    val onNext: () -> Unit,
    val onRepeat: () -> Unit,
    val onPlayQueueIndex: (Int) -> Unit,
    val onRemoveQueueIndex: (Int) -> Unit,
    val onSleepTimer: (SleepTimerChoice) -> Unit = {},
)

/**
 * The full player. It is a media surface - artwork, an artwork-tinted backdrop and light-on-dark
 * controls - so it stays dark in the light theme too, the way the artwork it frames does.
 */
@Composable
fun NowPlayingContent(
    state: PlaybackUiState,
    liked: Boolean,
    artworkBackdrop: Boolean,
    actions: PlayerActions,
    modifier: Modifier = Modifier,
    sleepTimer: SleepTimerState = SleepTimerState.Off,
) {
    MediaDarkTheme {
        NowPlayingBody(state, liked, artworkBackdrop, actions, modifier, sleepTimer)
    }
}

@Composable
private fun NowPlayingBody(
    state: PlaybackUiState,
    liked: Boolean,
    artworkBackdrop: Boolean,
    actions: PlayerActions,
    modifier: Modifier,
    sleepTimer: SleepTimerState,
) {
    var showQueue by remember { mutableStateOf(false) }
    val colors = MusicTheme.colors
    val sampled = rememberArtworkColor(state.artworkUrl, colors.accent)
    val tint by animateColorAsState(if (artworkBackdrop) sampled else colors.accent, tween(700), label = "playerTint")

    val density = LocalDensity.current
    val dragOffset = remember { Animatable(0f) }
    val scope = rememberCoroutineScope()
    val dismissThreshold = with(density) { 140.dp.toPx() }

    Box(
        modifier
            .fillMaxSize()
            .graphicsLayer {
                translationY = dragOffset.value
                val f = (dragOffset.value / (size.height.coerceAtLeast(1f))).coerceIn(0f, 1f)
                scaleX = 1f - f * 0.06f
                scaleY = 1f - f * 0.06f
            }
            .clip(Shapes.sheet)
            .background(colors.background)
            .draggable(
                orientation = Orientation.Vertical,
                state = rememberDraggableState { delta ->
                    scope.launch { dragOffset.snapTo((dragOffset.value + delta).coerceAtLeast(0f)) }
                },
                onDragStopped = { velocity ->
                    if (dragOffset.value > dismissThreshold || velocity > 2500f) {
                        actions.onCollapse()
                    } else {
                        dragOffset.animateTo(0f, spring(dampingRatio = 0.8f))
                    }
                },
            ),
    ) {
        AnimatedBackdrop(tint = tint)

        Column(
            Modifier
                .fillMaxSize()
                .statusBarsPadding()
                .navigationBarsPadding()
                .padding(horizontal = Spacing.xxl),
            horizontalAlignment = Alignment.CenterHorizontally,
        ) {
            TopBar(
                queueSize = state.queue.size,
                currentIndex = state.currentIndex,
                onCollapse = actions.onCollapse,
                onMore = actions.onMore,
            )

            // Artwork takes whatever vertical space is left, staying square and centered - works
            // from compact phones to tablets/landscape.
            Box(
                Modifier.weight(1f).fillMaxWidth().padding(vertical = Spacing.lg),
                contentAlignment = Alignment.Center,
            ) {
                PlayerArtwork(state = state, glow = tint)
            }

            TitleRow(state = state, liked = liked, onToggleLike = actions.onToggleLike)
            state.errorMessage?.let { error ->
                InfoBanner(
                    text = error,
                    icon = Icons.Rounded.ErrorOutline,
                    tint = colors.danger,
                    modifier = Modifier.padding(top = Spacing.sm).widthIn(max = 560.dp).fillMaxWidth(),
                )
            }
            Spacer(Modifier.height(Spacing.lg))
            SeekBar(
                positionMs = state.positionMs,
                durationMs = state.durationMs,
                onSeek = actions.onSeek,
                modifier = Modifier.widthIn(max = 560.dp).fillMaxWidth(),
            )
            Spacer(Modifier.height(Spacing.md))
            Controls(
                state = state,
                onShuffle = actions.onShuffle,
                onPrevious = actions.onPrevious,
                onToggle = actions.onTogglePlay,
                onNext = actions.onNext,
                onRepeat = actions.onRepeat,
            )
            Spacer(Modifier.height(Spacing.lg))
            Row(
                Modifier.widthIn(max = 560.dp).fillMaxWidth().padding(bottom = Spacing.md),
                verticalAlignment = Alignment.CenterVertically,
            ) {
                StatusBadge(text = "Downloaded · on device", color = colors.success, icon = Icons.Rounded.DownloadDone)
                Spacer(Modifier.weight(1f))
                SleepTimerButton(state = sleepTimer, onChoose = actions.onSleepTimer, tint = colors.onMedia.copy(alpha = 0.85f))
                CircleIconButton(
                    Icons.AutoMirrored.Rounded.QueueMusic,
                    contentDescription = "Queue",
                    onClick = { showQueue = true },
                    tint = colors.onMedia.copy(alpha = 0.85f),
                )
            }
        }
    }

    if (showQueue) {
        QueueSheet(
            state = state,
            onPlayIndex = actions.onPlayQueueIndex,
            onRemoveIndex = actions.onRemoveQueueIndex,
            onDismiss = { showQueue = false },
        )
    }
}

/** Artwork-colored gradient with two slowly drifting glows - subtle motion, never distracting. */
@Composable
private fun AnimatedBackdrop(tint: Color) {
    val colors = MusicTheme.colors
    val drift = rememberInfiniteTransition(label = "backdrop")
    val t by drift.animateFloat(0f, 1f, infiniteRepeatable(tween(14000, easing = LinearEasing), AnimationRepeatMode.Reverse), label = "drift")
    Box(
        Modifier
            .fillMaxSize()
            .background(Brush.verticalGradient(listOf(lerp(colors.background, tint, 0.55f), lerp(colors.background, tint, 0.18f), colors.background)))
            .accentGlow(tint.copy(alpha = 0.45f), Offset(0.15f + 0.7f * t, 0.12f), 0.9f)
            .accentGlow(tint.copy(alpha = 0.25f), Offset(0.85f - 0.6f * t, 0.55f), 0.8f),
    )
}

@Composable
private fun TopBar(queueSize: Int, currentIndex: Int, onCollapse: () -> Unit, onMore: () -> Unit) {
    val colors = MusicTheme.colors
    Row(Modifier.fillMaxWidth().padding(top = Spacing.sm), verticalAlignment = Alignment.CenterVertically) {
        CircleIconButton(Icons.Rounded.KeyboardArrowDown, "Minimize player", onClick = onCollapse, iconSize = 30.dp)
        Column(Modifier.weight(1f), horizontalAlignment = Alignment.CenterHorizontally) {
            Text("NOW PLAYING", style = EyebrowStyle, color = colors.onMedia.copy(alpha = 0.7f))
            if (queueSize > 1) {
                Text(
                    "${(currentIndex + 1).coerceAtMost(queueSize)} of $queueSize in queue",
                    style = MaterialTheme.typography.labelMedium,
                    color = colors.onMedia.copy(alpha = 0.9f),
                )
            }
        }
        CircleIconButton(Icons.Rounded.MoreHoriz, "Song options", onClick = onMore)
    }
}

@Composable
private fun PlayerArtwork(state: PlaybackUiState, glow: Color) {
    // Artwork "breathes": full size while playing, slightly inset when paused.
    val scale by animateFloatAsState(
        if (state.isPlaying) 1f else 0.88f,
        spring(dampingRatio = 0.7f, stiffness = 300f),
        label = "artScale",
    )
    AnimatedContent(
        targetState = state.songId to state.artworkUrl,
        transitionSpec = {
            (slideInHorizontally(tween(350)) { it / 3 } + fadeIn(tween(350)) + scaleIn(tween(350), initialScale = 0.92f)) togetherWith
                (slideOutHorizontally(tween(300)) { -it / 3 } + fadeOut(tween(250)))
        },
        label = "playerArt",
        modifier = Modifier.widthIn(max = 520.dp),
    ) { (_, art) ->
        Artwork(
            url = art,
            seed = state.title,
            shape = Shapes.artworkLarge,
            contentDescription = "Album artwork for ${state.displayTitle}",
            modifier = Modifier
                .aspectRatio(1f, matchHeightConstraintsFirst = true)
                .graphicsLayer {
                    scaleX = scale
                    scaleY = scale
                }
                .shadow(40.dp, Shapes.artworkLarge, ambientColor = glow, spotColor = glow),
        )
    }
}

@Composable
private fun TitleRow(state: PlaybackUiState, liked: Boolean, onToggleLike: () -> Unit) {
    val colors = MusicTheme.colors
    val heartScale = remember { Animatable(1f) }
    LaunchedEffect(liked) {
        if (liked) {
            heartScale.animateTo(1.3f, tween(120))
            heartScale.animateTo(1f, spring(dampingRatio = 0.4f))
        }
    }
    Row(Modifier.widthIn(max = 560.dp).fillMaxWidth(), verticalAlignment = Alignment.CenterVertically) {
        Column(Modifier.weight(1f)) {
            // Scroll (with soft faded edges) only when the title doesn't fit; short titles stay put.
            val title = state.displayTitle.ifBlank { "Unknown title" }
            val titleStyle = MaterialTheme.typography.headlineSmall
            val measurer = rememberTextMeasurer()
            BoxWithConstraints(Modifier.fillMaxWidth()) {
                val overflows = remember(title, titleStyle, constraints.maxWidth) {
                    measurer.measure(title, titleStyle, maxLines = 1, softWrap = false).size.width > constraints.maxWidth
                }
                Text(
                    title,
                    style = titleStyle,
                    color = colors.onMedia,
                    maxLines = 1,
                    modifier = if (overflows) Modifier.fadingEdges().basicMarquee(initialDelayMillis = 2500) else Modifier,
                )
            }
            Text(
                state.artist.ifBlank { "Unknown artist" },
                style = MaterialTheme.typography.titleMedium,
                color = colors.onMedia.copy(alpha = 0.7f),
                maxLines = 1,
                overflow = TextOverflow.Ellipsis,
            )
        }
        CircleIconButton(
            icon = if (liked) Icons.Rounded.Favorite else Icons.Rounded.FavoriteBorder,
            contentDescription = if (liked) "Remove from Liked Songs" else "Add to Liked Songs",
            onClick = onToggleLike,
            tint = if (liked) colors.accentSecondary else colors.onMedia.copy(alpha = 0.85f),
            modifier = Modifier.graphicsLayer {
                scaleX = heartScale.value
                scaleY = heartScale.value
            },
        )
    }
}

@Composable
private fun Controls(
    state: PlaybackUiState,
    onShuffle: () -> Unit,
    onPrevious: () -> Unit,
    onToggle: () -> Unit,
    onNext: () -> Unit,
    onRepeat: () -> Unit,
) {
    val colors = MusicTheme.colors
    val off = colors.onMedia.copy(alpha = 0.6f)

    // Brief confirmation when shuffle/repeat changes, so the mode is never ambiguous
    // (the repeat-one vs repeat-all icons differ only by a tiny "1").
    var hint by remember { mutableStateOf<String?>(null) }
    var lastRepeat by remember { mutableStateOf(state.repeatMode) }
    var lastShuffle by remember { mutableStateOf(state.shuffleEnabled) }
    LaunchedEffect(state.repeatMode, state.shuffleEnabled) {
        val changed = when {
            state.repeatMode != lastRepeat -> when (state.repeatMode) {
                RepeatMode.ONE -> "Repeating this song"
                RepeatMode.ALL -> "Repeating the queue"
                else -> "Repeat off"
            }
            state.shuffleEnabled != lastShuffle -> if (state.shuffleEnabled) "Shuffle on" else "Shuffle off"
            else -> null
        }
        lastRepeat = state.repeatMode
        lastShuffle = state.shuffleEnabled
        if (changed != null) {
            hint = changed
            delay(1600)
            hint = null
        }
    }

    Box(Modifier.widthIn(max = 560.dp).fillMaxWidth(), contentAlignment = Alignment.TopCenter) {
    AnimatedVisibility(
        visible = hint != null,
        enter = fadeIn() + slideInVertically { it / 2 },
        exit = fadeOut(),
        modifier = Modifier.offset(y = (-44).dp).zIndex(1f),
    ) {
        Text(
            hint.orEmpty(),
            style = MaterialTheme.typography.labelLarge,
            color = colors.onMedia,
            modifier = Modifier
                .clip(Shapes.pill)
                .background(colors.mediaScrim.copy(alpha = 0.55f))
                .padding(horizontal = Spacing.md, vertical = 6.dp)
                .semantics { liveRegion = LiveRegionMode.Polite },
        )
    }
    Row(
        Modifier.fillMaxWidth(),
        horizontalArrangement = Arrangement.SpaceBetween,
        verticalAlignment = Alignment.CenterVertically,
    ) {
        ToggleIcon(
            icon = Icons.Rounded.Shuffle,
            description = if (state.shuffleEnabled) "Shuffle on" else "Shuffle off",
            active = state.shuffleEnabled,
            onClick = onShuffle,
            activeTint = colors.accentSecondary,
            inactiveTint = off,
        )
        CircleIconButton(Icons.Rounded.SkipPrevious, "Previous", onClick = onPrevious, size = 56.dp, iconSize = 36.dp, tint = colors.onMedia)
        PlayPauseButton(isPlaying = state.isPlaying, onClick = onToggle, size = 76.dp)
        CircleIconButton(Icons.Rounded.SkipNext, "Next", onClick = onNext, size = 56.dp, iconSize = 36.dp, tint = colors.onMedia)
        ToggleIcon(
            icon = if (state.repeatMode == RepeatMode.ONE) Icons.Rounded.RepeatOne else Icons.Rounded.Repeat,
            description = when (state.repeatMode) {
                RepeatMode.ONE -> "Repeating this song. Tap to repeat the queue"
                RepeatMode.ALL -> "Repeating the queue. Tap to turn repeat off"
                else -> "Repeat off. Tap to repeat this song"
            },
            active = state.repeatMode != RepeatMode.OFF,
            onClick = onRepeat,
            activeTint = colors.accentSecondary,
            inactiveTint = off,
        )
    }
    }
}

/** Icon toggle with a small dot under it when active (Spotify-style). */
@Composable
private fun ToggleIcon(
    icon: androidx.compose.ui.graphics.vector.ImageVector,
    description: String,
    active: Boolean,
    onClick: () -> Unit,
    activeTint: Color,
    inactiveTint: Color,
) {
    val tint by animateColorAsState(if (active) activeTint else inactiveTint, label = "toggleTint")
    Box(contentAlignment = Alignment.BottomCenter) {
        CircleIconButton(icon, description, onClick = onClick, tint = tint)
        if (active) {
            Box(Modifier.padding(bottom = 4.dp).size(4.dp).clip(Shapes.pill).background(activeTint))
        }
    }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
private fun QueueSheet(
    state: PlaybackUiState,
    onPlayIndex: (Int) -> Unit,
    onRemoveIndex: (Int) -> Unit,
    onDismiss: () -> Unit,
) {
    val colors = MusicTheme.colors
    val listState = rememberLazyListState(initialFirstVisibleItemIndex = state.currentIndex.coerceAtLeast(0))
    ModalBottomSheet(
        onDismissRequest = onDismiss,
        sheetState = rememberModalBottomSheetState(skipPartiallyExpanded = false),
        containerColor = colors.surface,
        shape = Shapes.sheet,
        dragHandle = { BottomSheetDefaults.DragHandle(color = colors.textLow) },
    ) {
        Row(Modifier.fillMaxWidth().padding(horizontal = Spacing.gutter, vertical = Spacing.sm), verticalAlignment = Alignment.CenterVertically) {
            Column(Modifier.weight(1f)) {
                Text("Up next", style = MaterialTheme.typography.titleLarge, color = colors.textHigh)
                val remaining = state.queue.drop(state.currentIndex + 1)
                val remainingMs = remaining.sumOf { it.durationMs }
                Text(
                    buildString {
                        append(if (remaining.size == 1) "1 song" else "${remaining.size} songs")
                        if (remainingMs > 0) append(" · ${formatDuration(remainingMs)}")
                        if (state.shuffleEnabled) append(" · shuffle on")
                    },
                    style = MaterialTheme.typography.bodySmall,
                    color = colors.textMedium,
                )
            }
        }
        LazyColumn(state = listState, modifier = Modifier.navigationBarsPadding()) {
            itemsIndexed(state.queue, key = { index, song -> "${song.id}-$index" }) { index, song ->
                val current = index == state.currentIndex
                SongRow(
                    title = song.displayTitle,
                    subtitle = song.artist.ifBlank { "Unknown artist" },
                    artworkUrl = song.thumbnailUrl,
                    isCurrent = current,
                    isPlaying = current && state.isPlaying,
                    meta = song.durationMs.takeIf { it > 0 }?.let(::formatDuration),
                    onClick = { onPlayIndex(index) },
                    modifier = Modifier.animateItem(),
                ) {
                    if (current) {
                        // Same footprint as the remove button so titles line up and never hit the edge.
                        Box(Modifier.size(48.dp), contentAlignment = Alignment.Center) {
                            Text("NOW", style = EyebrowStyle, color = colors.accentSecondary)
                        }
                    } else {
                        CircleIconButton(Icons.Rounded.Close, "Remove ${song.displayTitle} from queue", onClick = { onRemoveIndex(index) }, tint = colors.textLow, iconSize = 20.dp)
                    }
                }
            }
        }
    }
}
