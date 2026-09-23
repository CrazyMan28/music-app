package com.crazyman28.musicapp.ui.playlist

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.statusBarsPadding
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.LazyListState
import androidx.compose.foundation.lazy.itemsIndexed
import androidx.compose.foundation.lazy.rememberLazyListState
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.rounded.DeleteOutline
import androidx.compose.material.icons.rounded.DriveFileRenameOutline
import androidx.compose.material.icons.rounded.MoreVert
import androidx.compose.material.icons.rounded.MusicNote
import androidx.compose.material.icons.rounded.PlayArrow
import androidx.compose.material.icons.rounded.Search
import androidx.compose.material.icons.rounded.Shuffle
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.derivedStateOf
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.shadow
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.semantics.heading
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.hilt.navigation.compose.hiltViewModel
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import com.crazyman28.musicapp.data.db.SongEntity
import com.crazyman28.musicapp.data.model.PlaylistSummary
import com.crazyman28.musicapp.ui.common.SongActionsHost
import com.crazyman28.musicapp.ui.common.displayTitle
import com.crazyman28.musicapp.ui.common.SongActionsViewModel
import com.crazyman28.musicapp.ui.components.ActionSheet
import com.crazyman28.musicapp.ui.components.CircleIconButton
import com.crazyman28.musicapp.ui.components.ConfirmDialog
import com.crazyman28.musicapp.ui.components.DetailTopBar
import com.crazyman28.musicapp.ui.components.EmptyState
import com.crazyman28.musicapp.ui.components.GradientButton
import com.crazyman28.musicapp.ui.components.NameDialog
import com.crazyman28.musicapp.ui.components.SheetAction
import com.crazyman28.musicapp.ui.components.SkeletonList
import com.crazyman28.musicapp.ui.components.SongRow
import com.crazyman28.musicapp.ui.components.TonalButton
import com.crazyman28.musicapp.ui.components.accentGlow
import com.crazyman28.musicapp.ui.components.formatDuration
import com.crazyman28.musicapp.ui.components.rememberArtworkColor
import com.crazyman28.musicapp.ui.components.songCountLabel
import com.crazyman28.musicapp.ui.library.PlaylistCover
import com.crazyman28.musicapp.ui.shell.LocalAppNavigator
import com.crazyman28.musicapp.ui.shell.LocalBottomChromePadding
import com.crazyman28.musicapp.ui.theme.EyebrowStyle
import com.crazyman28.musicapp.ui.theme.MusicTheme
import com.crazyman28.musicapp.ui.theme.Shapes
import com.crazyman28.musicapp.ui.theme.Spacing

@Composable
fun PlaylistDetailScreen(
    onBack: () -> Unit,
    modifier: Modifier = Modifier,
    viewModel: PlaylistDetailViewModel = hiltViewModel(),
    songActionsViewModel: SongActionsViewModel = hiltViewModel(),
) {
    val navigator = LocalAppNavigator.current
    val playlist by viewModel.playlist.collectAsStateWithLifecycle()
    val summary by viewModel.summary.collectAsStateWithLifecycle()
    val songs by viewModel.songs.collectAsStateWithLifecycle()
    val playback by viewModel.playback.collectAsStateWithLifecycle()
    val bottomPadding = LocalBottomChromePadding.current
    val listState = rememberLazyListState()
    val collapsed by rememberCollapsedFraction(listState)

    var showMenu by remember { mutableStateOf(false) }
    var showRename by remember { mutableStateOf(false) }
    var showDelete by remember { mutableStateOf(false) }
    var actionSong by remember { mutableStateOf<SongEntity?>(null) }

    val name = playlist?.name ?: summary?.name ?: "Playlist"
    val isLiked = summary?.isLiked == true

    Box(modifier.fillMaxSize()) {
        LazyColumn(
            state = listState,
            modifier = Modifier.fillMaxSize(),
            contentPadding = PaddingValues(bottom = bottomPadding + Spacing.xl),
        ) {
            item(key = "hero") {
                PlaylistHero(
                    name = name,
                    summary = summary,
                    songs = songs.orEmpty(),
                    onPlay = viewModel::playAll,
                    onShuffle = viewModel::shuffle,
                )
            }
            val list = songs
            when {
                list == null -> item(key = "loading") { SkeletonList(count = 5) }
                list.isEmpty() -> item(key = "empty") {
                    EmptyState(
                        icon = Icons.Rounded.MusicNote,
                        title = if (isLiked) "No liked songs yet" else "This playlist is empty",
                        message = if (isLiked) "Tap the heart in the player to save songs here." else
                            "Long-press any song in your library and choose “Add to playlist”, or find something new.",
                        actionLabel = "Find songs",
                        actionIcon = Icons.Rounded.Search,
                        onAction = { navigator.openSearch() },
                        compact = true,
                    )
                }
                else -> itemsIndexed(list, key = { _, song -> song.id }) { _, song ->
                    SongRow(
                        title = song.displayTitle,
                        subtitle = song.artist.ifBlank { "Unknown artist" },
                        artworkUrl = song.thumbnailUrl,
                        meta = song.durationMs.takeIf { it > 0 }?.let(::formatDuration),
                        isCurrent = song.id == playback.songId,
                        isPlaying = playback.isPlaying,
                        onClick = { viewModel.playSong(song) },
                        onLongClick = { actionSong = song },
                        onMoreClick = { actionSong = song },
                        modifier = Modifier.animateItem(),
                    )
                }
            }
        }

        DetailTopBar(title = name, collapsedFraction = collapsed, onBack = onBack) {
            CircleIconButton(Icons.Rounded.MoreVert, "Playlist options", onClick = { showMenu = true })
        }
    }

    if (showMenu) {
        ActionSheet(
            title = name,
            subtitle = summary?.let { songCountLabel(it.songCount) },
            artworkUrl = null,
            headerArtwork = { summary?.let { PlaylistCover(it, Modifier.size(56.dp)) } },
            actions = buildList {
                add(SheetAction("Play", Icons.Rounded.PlayArrow) { viewModel.playAll() })
                add(SheetAction("Shuffle play", Icons.Rounded.Shuffle) { viewModel.shuffle() })
                if (!isLiked) add(SheetAction("Rename", Icons.Rounded.DriveFileRenameOutline) { showRename = true })
                add(SheetAction("Delete playlist", Icons.Rounded.DeleteOutline, destructive = true) { showDelete = true })
            },
            onDismiss = { showMenu = false },
        )
    }
    if (showRename) {
        NameDialog(
            title = "Rename playlist",
            confirmLabel = "Save",
            initial = name,
            onConfirm = {
                viewModel.rename(it)
                showRename = false
            },
            onDismiss = { showRename = false },
        )
    }
    if (showDelete) {
        ConfirmDialog(
            title = "Delete “$name”?",
            message = "The playlist is removed. Songs stay in your library.",
            confirmLabel = "Delete",
            onConfirm = {
                showDelete = false
                viewModel.deletePlaylist(onDeleted = onBack)
            },
            onDismiss = { showDelete = false },
        )
    }

    SongActionsHost(
        viewModel = songActionsViewModel,
        song = actionSong,
        onDismiss = { actionSong = null },
        contextPlaylistId = viewModel.playlistId,
        contextPlaylistName = name,
    )
}

@Composable
private fun PlaylistHero(
    name: String,
    summary: PlaylistSummary?,
    songs: List<SongEntity>,
    onPlay: () -> Unit,
    onShuffle: () -> Unit,
) {
    val colors = MusicTheme.colors
    val tint = rememberArtworkColor(summary?.artworkUrls?.firstOrNull(), colors.accent)
    val totalMs = songs.sumOf { it.durationMs }
    Column(
        Modifier
            .fillMaxWidth()
            .accentGlow(tint.copy(alpha = 0.5f), centerFraction = Offset(0.5f, 0.15f), radiusFraction = 0.9f)
            .statusBarsPadding()
            .padding(top = 56.dp, start = Spacing.gutter, end = Spacing.gutter, bottom = Spacing.md),
        horizontalAlignment = Alignment.CenterHorizontally,
    ) {
        Box(Modifier.fillMaxWidth(0.62f).widthIn(max = 280.dp)) {
            if (summary != null) {
                PlaylistCover(summary, Modifier.fillMaxWidth().shadow(32.dp, Shapes.artworkMedium, spotColor = tint, ambientColor = tint))
            }
        }
        Spacer(Modifier.height(Spacing.xl))
        Text("PLAYLIST", style = EyebrowStyle, color = colors.textMedium)
        Spacer(Modifier.height(Spacing.xs))
        Text(
            name,
            style = MaterialTheme.typography.headlineLarge,
            color = colors.textHigh,
            textAlign = TextAlign.Center,
            maxLines = 2,
            overflow = TextOverflow.Ellipsis,
            modifier = Modifier.semantics { heading() },
        )
        Spacer(Modifier.height(Spacing.xs))
        Text(
            songCountLabel(songs.size) + if (totalMs > 0) " · ${formatDuration(totalMs)}" else "",
            style = MaterialTheme.typography.bodyMedium,
            color = colors.textMedium,
        )
        if (songs.isNotEmpty()) {
            Spacer(Modifier.height(Spacing.xl))
            Row(Modifier.widthIn(max = 480.dp).fillMaxWidth(), horizontalArrangement = Arrangement.spacedBy(Spacing.md)) {
                GradientButton(text = "Play", icon = Icons.Rounded.PlayArrow, onClick = onPlay, modifier = Modifier.weight(1f))
                TonalButton(text = "Shuffle", icon = Icons.Rounded.Shuffle, onClick = onShuffle, modifier = Modifier.weight(1f))
            }
        }
    }
}

/** 0 while the hero is visible, ramping to 1 as it scrolls away - drives the top bar fill. */
@Composable
fun rememberCollapsedFraction(listState: LazyListState) = run {
    val threshold = with(LocalDensity.current) { 220.dp.toPx() }
    remember(listState) {
        derivedStateOf {
            if (listState.firstVisibleItemIndex > 0) 1f
            else (listState.firstVisibleItemScrollOffset / threshold).coerceIn(0f, 1f)
        }
    }
}
