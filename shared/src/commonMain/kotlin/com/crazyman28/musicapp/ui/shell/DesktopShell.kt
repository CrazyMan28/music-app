package com.crazyman28.musicapp.ui.shell

import androidx.compose.animation.animateColorAsState
import androidx.compose.animation.core.tween
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.itemsIndexed
import androidx.compose.foundation.lazy.rememberLazyListState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.rounded.QueueMusic
import androidx.compose.material.icons.automirrored.rounded.VolumeDown
import androidx.compose.material.icons.automirrored.rounded.VolumeOff
import androidx.compose.material.icons.automirrored.rounded.VolumeUp
import androidx.compose.material.icons.rounded.Close
import androidx.compose.material.icons.rounded.Devices
import androidx.compose.material.icons.rounded.GraphicEq
import androidx.compose.material.icons.rounded.PictureInPictureAlt
import androidx.compose.material.icons.rounded.Repeat
import androidx.compose.material.icons.rounded.RepeatOne
import androidx.compose.material.icons.rounded.Shuffle
import androidx.compose.material.icons.rounded.SkipNext
import androidx.compose.material.icons.rounded.SkipPrevious
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Slider
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.runtime.staticCompositionLocalOf
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.geometry.CornerRadius
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.selected
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import com.crazyman28.musicapp.playback.PlaybackUiState
import com.crazyman28.musicapp.playback.RepeatMode
import com.crazyman28.musicapp.playback.VolumeControl
import com.crazyman28.musicapp.ui.common.displayTitle
import com.crazyman28.musicapp.ui.components.Artwork
import com.crazyman28.musicapp.ui.components.CircleIconButton
import com.crazyman28.musicapp.ui.components.GradientIconTile
import com.crazyman28.musicapp.ui.components.PlayPauseButton
import com.crazyman28.musicapp.ui.components.SeekBar
import com.crazyman28.musicapp.ui.components.SongRow
import com.crazyman28.musicapp.ui.components.formatDuration
import com.crazyman28.musicapp.ui.components.pressable
import com.crazyman28.musicapp.ui.theme.EyebrowStyle
import com.crazyman28.musicapp.ui.theme.MusicTheme
import com.crazyman28.musicapp.ui.theme.Shapes
import com.crazyman28.musicapp.ui.theme.Spacing
import kotlin.math.roundToInt
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow

/**
 * What the desktop app hands [AppShell] so it can offer the PC layout. Android passes nothing and
 * keeps the phone layout everywhere.
 */
class DesktopShellOptions(
    /** The player's own volume, for the slider in the player bar. */
    val volume: VolumeControl? = null,
    /** Opens or closes the always-on-top mini player window. */
    val onToggleMiniPlayer: (() -> Unit)? = null,
    /** Bumped by Ctrl+F: the shell opens Search and focuses its field. */
    val searchRequests: StateFlow<Int>? = null,
    /** Drawn over everything, e.g. the drag-and-drop target. */
    val overlay: @Composable () -> Unit = {},
    /** One-line results to show in the app's snackbar, e.g. "Added 3 songs" after a drop. */
    val messages: Flow<String>? = null,
)

/**
 * A one-shot "focus the search field" request that survives the trip through navigation: the
 * shell requests it, then opens Search; the Search screen consumes it once it is on screen.
 */
class SearchFocusSignal {
    private val _pending = MutableStateFlow(0)

    /** Changes on every request, so a screen can key an effect on it. */
    val pending: StateFlow<Int> = _pending

    private var consumed = 0

    fun request() {
        _pending.value += 1
    }

    /** True exactly once per request. */
    fun consume(): Boolean {
        if (consumed == _pending.value) return false
        consumed = _pending.value
        return true
    }
}

/** Provided by the shell; the Search screen focuses its field when a request is pending. */
val LocalSearchFocusSignal = staticCompositionLocalOf<SearchFocusSignal?> { null }

/**
 * The width class the shell is laid out for. Screens can use more columns at [WindowWidthClass.EXPANDED];
 * on phones it is always [WindowWidthClass.COMPACT], so their layouts are untouched.
 */
val LocalWindowWidthClass = staticCompositionLocalOf { WindowWidthClass.COMPACT }

/** Width of the screen area beside the PC layout's sidebar; [Dp.Unspecified] in the phone layout. */
val LocalShellContentWidth = staticCompositionLocalOf { Dp.Unspecified }

/**
 * How many columns a song list should use: one on phones, and on the desktop as many ~440dp
 * columns as fit (up to three), so a wide window shows more songs instead of very long rows.
 */
fun songListColumns(widthClass: WindowWidthClass, contentWidth: Dp): Int =
    if (widthClass != WindowWidthClass.EXPANDED || contentWidth == Dp.Unspecified) 1 else (contentWidth / 440.dp).toInt().coerceIn(1, 3)

/**
 * Picks the PC layout when [wideEnabled] (desktop only) and the window is in the expanded width
 * class, otherwise the phone layout.
 */
@Composable
fun AdaptiveShellLayout(
    wideEnabled: Boolean,
    wide: @Composable () -> Unit,
    compact: @Composable () -> Unit,
) {
    if (!wideEnabled) {
        compact()
        return
    }
    BoxWithConstraints(Modifier.fillMaxSize()) {
        if (WindowWidthClass.fromWidth(maxWidth) == WindowWidthClass.EXPANDED) wide() else compact()
    }
}

/** The sidebar's fixed width: wide enough for "Settings" with an icon, narrow enough for 840dp. */
val SideNavigationWidth: Dp = 224.dp

/** The PC layout's left sidebar: the app's sections, Sync and the mini player. */
@Composable
fun SideNavigation(
    selectedRoute: String?,
    onSelect: (TopLevelTab) -> Unit,
    onOpenSync: () -> Unit,
    onToggleMiniPlayer: (() -> Unit)?,
    modifier: Modifier = Modifier,
) {
    val colors = MusicTheme.colors
    Column(
        modifier
            .width(SideNavigationWidth)
            .fillMaxHeight()
            .background(colors.surface)
            .padding(horizontal = Spacing.md, vertical = Spacing.lg),
        verticalArrangement = Arrangement.spacedBy(Spacing.xs),
    ) {
        Row(
            Modifier.padding(start = Spacing.sm, bottom = Spacing.xl),
            verticalAlignment = Alignment.CenterVertically,
        ) {
            GradientIconTile(Icons.Rounded.GraphicEq, colors.accentGradient, Modifier.size(32.dp), shape = Shapes.artworkSmall, iconFraction = 0.6f)
            Spacer(Modifier.width(Spacing.md))
            Text("MusicApp", style = MaterialTheme.typography.titleMedium, fontWeight = FontWeight.Bold, color = colors.textHigh)
        }
        TopLevelTabs.forEach { tab ->
            val selected = selectedRoute == tab.route
            SideNavItem(
                label = tab.label,
                icon = if (selected) tab.selectedIcon else tab.icon,
                selected = selected,
                onClick = { onSelect(tab) },
            )
        }
        Spacer(Modifier.weight(1f))
        SideNavItem(label = "Sync", icon = Icons.Rounded.Devices, selected = false, onClick = onOpenSync)
        onToggleMiniPlayer?.let { SideNavItem(label = "Mini player", icon = Icons.Rounded.PictureInPictureAlt, selected = false, onClick = it) }
    }
}

@Composable
private fun SideNavItem(label: String, icon: ImageVector, selected: Boolean, onClick: () -> Unit) {
    val colors = MusicTheme.colors
    val tint by animateColorAsState(if (selected) colors.textHigh else colors.textMedium, tween(200), label = "sideNavTint")
    Row(
        Modifier
            .fillMaxWidth()
            .height(44.dp)
            .clip(Shapes.pill)
            .then(
                if (selected) {
                    Modifier.background(Brush.horizontalGradient(listOf(colors.accent.copy(alpha = 0.32f), colors.accentSecondary.copy(alpha = 0.18f))))
                } else {
                    Modifier
                },
            )
            .pressable(onClick = onClick, role = Role.Tab, pressedScale = 0.97f)
            .semantics(mergeDescendants = true) { this.selected = selected }
            .padding(horizontal = Spacing.md),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Icon(icon, contentDescription = null, tint = tint, modifier = Modifier.size(22.dp))
        Spacer(Modifier.width(Spacing.md))
        Text(
            label,
            style = MaterialTheme.typography.labelLarge,
            fontWeight = if (selected) FontWeight.Bold else FontWeight.Medium,
            color = tint,
            maxLines = 1,
        )
    }
}

/** Height of [DesktopPlayerBar]. */
val DesktopPlayerBarHeight: Dp = 92.dp

/**
 * The PC layout's persistent player bar: art and title (click to open the full player), transport
 * controls with a seek bar, and queue, volume and mini-player controls.
 */
@Composable
fun DesktopPlayerBar(
    state: PlaybackUiState,
    volume: Int?,
    onTogglePlay: () -> Unit,
    onNext: () -> Unit,
    onPrevious: () -> Unit,
    onSeek: (Long) -> Unit,
    onVolumeChange: (Int) -> Unit,
    onToggleShuffle: () -> Unit,
    onCycleRepeat: () -> Unit,
    onToggleQueue: () -> Unit,
    onExpand: () -> Unit,
    onToggleMiniPlayer: (() -> Unit)?,
    modifier: Modifier = Modifier,
    queueOpen: Boolean = false,
) {
    val colors = MusicTheme.colors
    Row(
        modifier
            .fillMaxWidth()
            .height(DesktopPlayerBarHeight)
            .background(colors.surface)
            .padding(horizontal = Spacing.lg),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        // Left: what is playing. Opens the full player, like tapping the phone's mini player.
        Row(
            Modifier
                .weight(0.3f)
                .clip(Shapes.input)
                .pressable(onClick = onExpand, pressedScale = 0.98f, onClickLabel = "Open player")
                .padding(Spacing.xs),
            verticalAlignment = Alignment.CenterVertically,
        ) {
            Artwork(url = state.artworkUrl, seed = state.title, size = 60.dp, shape = Shapes.artworkSmall)
            Spacer(Modifier.width(Spacing.md))
            Column(Modifier.weight(1f)) {
                Text(
                    state.displayTitle.ifBlank { "Nothing playing" },
                    style = MaterialTheme.typography.titleSmall,
                    color = colors.textHigh,
                    maxLines = 1,
                    overflow = TextOverflow.Ellipsis,
                )
                val error = state.errorMessage
                Text(
                    error ?: state.artist.ifBlank { "Unknown artist" },
                    style = MaterialTheme.typography.bodySmall,
                    color = if (error != null) colors.danger else colors.textMedium,
                    maxLines = if (error != null) 2 else 1,
                    overflow = TextOverflow.Ellipsis,
                )
            }
        }

        // Middle: transport and seek.
        Column(Modifier.weight(0.42f).padding(horizontal = Spacing.lg), horizontalAlignment = Alignment.CenterHorizontally) {
            Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(Spacing.xs)) {
                CircleIconButton(
                    Icons.Rounded.Shuffle,
                    if (state.shuffleEnabled) "Shuffle on" else "Shuffle off",
                    onClick = onToggleShuffle,
                    size = 36.dp,
                    iconSize = 18.dp,
                    tint = if (state.shuffleEnabled) colors.accentSecondary else colors.textMedium,
                )
                CircleIconButton(Icons.Rounded.SkipPrevious, "Previous song", onClick = onPrevious, size = 40.dp)
                PlayPauseButton(isPlaying = state.isPlaying, onClick = onTogglePlay, size = 44.dp, elevated = false)
                CircleIconButton(Icons.Rounded.SkipNext, "Next song", onClick = onNext, size = 40.dp)
                CircleIconButton(
                    if (state.repeatMode == RepeatMode.ONE) Icons.Rounded.RepeatOne else Icons.Rounded.Repeat,
                    when (state.repeatMode) {
                        RepeatMode.OFF -> "Repeat off"
                        RepeatMode.ONE -> "Repeating this song"
                        RepeatMode.ALL -> "Repeating the queue"
                    },
                    onClick = onCycleRepeat,
                    size = 36.dp,
                    iconSize = 18.dp,
                    tint = if (state.repeatMode == RepeatMode.OFF) colors.textMedium else colors.accentSecondary,
                )
            }
            Row(verticalAlignment = Alignment.CenterVertically) {
                Text(formatDuration(state.positionMs), style = MaterialTheme.typography.labelSmall, color = colors.textLow)
                SeekBar(
                    positionMs = state.positionMs,
                    durationMs = state.durationMs,
                    onSeek = onSeek,
                    showLabels = false,
                    modifier = Modifier.weight(1f).padding(horizontal = Spacing.sm),
                    activeColor = colors.textHigh,
                    inactiveColor = colors.textHigh.copy(alpha = 0.14f),
                    labelColor = colors.textLow,
                )
                Text(
                    if (state.durationMs > 0) formatDuration(state.durationMs) else "--:--",
                    style = MaterialTheme.typography.labelSmall,
                    color = colors.textLow,
                )
            }
        }

        // Right: queue, volume, mini player.
        Row(
            Modifier.weight(0.28f),
            horizontalArrangement = Arrangement.End,
            verticalAlignment = Alignment.CenterVertically,
        ) {
            CircleIconButton(
                Icons.AutoMirrored.Rounded.QueueMusic,
                "Queue",
                onClick = onToggleQueue,
                size = 40.dp,
                iconSize = 20.dp,
                tint = if (queueOpen) colors.accentSecondary else colors.textMedium,
            )
            if (volume != null) VolumeSlider(volume = volume, onVolumeChange = onVolumeChange)
            onToggleMiniPlayer?.let {
                CircleIconButton(Icons.Rounded.PictureInPictureAlt, "Mini player", onClick = it, size = 40.dp, iconSize = 20.dp, tint = colors.textMedium)
            }
        }
    }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
private fun VolumeSlider(volume: Int, onVolumeChange: (Int) -> Unit) {
    val colors = MusicTheme.colors
    // Click the speaker to mute; click again to get the old volume back.
    var beforeMute by remember { mutableStateOf(volume.takeIf { it > 0 } ?: 100) }
    CircleIconButton(
        when {
            volume == 0 -> Icons.AutoMirrored.Rounded.VolumeOff
            volume < 50 -> Icons.AutoMirrored.Rounded.VolumeDown
            else -> Icons.AutoMirrored.Rounded.VolumeUp
        },
        if (volume == 0) "Unmute" else "Mute",
        onClick = {
            if (volume == 0) {
                onVolumeChange(beforeMute)
            } else {
                beforeMute = volume
                onVolumeChange(0)
            }
        },
        size = 40.dp,
        iconSize = 20.dp,
        tint = colors.textMedium,
    )
    // Material's default slider track is thick and heavy next to the 4dp seek bar, so the track and
    // thumb are drawn to match SeekBar while the Slider still provides dragging, keys and semantics.
    val active = colors.textHigh
    val inactive = colors.textHigh.copy(alpha = 0.14f)
    Slider(
        value = volume.toFloat(),
        onValueChange = { onVolumeChange(it.roundToInt()) },
        valueRange = 0f..100f,
        modifier = Modifier.width(112.dp).semantics { contentDescription = "Volume" },
        thumb = { Box(Modifier.size(12.dp).background(active, CircleShape)) },
        track = { state ->
            Canvas(Modifier.fillMaxWidth().height(4.dp)) {
                val span = state.valueRange.endInclusive - state.valueRange.start
                val fraction = ((state.value - state.valueRange.start) / span).coerceIn(0f, 1f)
                val radius = CornerRadius(size.height / 2)
                drawRoundRect(inactive, cornerRadius = radius)
                drawRoundRect(active, size = Size(size.width * fraction, size.height), cornerRadius = radius)
            }
        },
    )
}

/** Width of [QueuePanel]. */
val QueuePanelWidth: Dp = 340.dp

/** The queue as a side panel next to the content, instead of the phone's bottom sheet. */
@Composable
fun QueuePanel(
    state: PlaybackUiState,
    onPlayIndex: (Int) -> Unit,
    onRemoveIndex: (Int) -> Unit,
    onClose: () -> Unit,
    modifier: Modifier = Modifier,
) {
    val colors = MusicTheme.colors
    val listState = rememberLazyListState(initialFirstVisibleItemIndex = state.currentIndex.coerceAtLeast(0))
    Column(modifier.width(QueuePanelWidth).fillMaxHeight().background(colors.surface)) {
        Row(Modifier.fillMaxWidth().padding(start = Spacing.lg, end = Spacing.xs, top = Spacing.md, bottom = Spacing.xs), verticalAlignment = Alignment.CenterVertically) {
            Column(Modifier.weight(1f)) {
                Text("Up next", style = MaterialTheme.typography.titleLarge, color = colors.textHigh)
                val remaining = state.queue.drop(state.currentIndex + 1)
                Text(
                    if (remaining.size == 1) "1 song" else "${remaining.size} songs",
                    style = MaterialTheme.typography.bodySmall,
                    color = colors.textMedium,
                )
            }
            CircleIconButton(Icons.Rounded.Close, "Close queue", onClick = onClose, tint = colors.textMedium, iconSize = 20.dp)
        }
        LazyColumn(state = listState, modifier = Modifier.fillMaxSize()) {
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
                    artworkSize = 44.dp,
                ) {
                    if (current) {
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
