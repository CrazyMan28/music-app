package com.crazyman28.musicapp.ui.library

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.LazyListScope
import androidx.compose.foundation.lazy.LazyRow
import androidx.compose.foundation.lazy.items
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.rounded.PlaylistAdd
import androidx.compose.material.icons.automirrored.rounded.Sort
import androidx.compose.material.icons.rounded.Add
import androidx.compose.material.icons.rounded.AutoAwesome
import androidx.compose.material.icons.rounded.Check
import androidx.compose.material.icons.rounded.Close
import androidx.compose.material.icons.rounded.ErrorOutline
import androidx.compose.material.icons.rounded.FileUpload
import androidx.compose.material.icons.rounded.LibraryMusic
import androidx.compose.material.icons.rounded.MusicNote
import androidx.compose.material.icons.rounded.Person
import androidx.compose.material.icons.rounded.PlayArrow
import androidx.compose.material.icons.rounded.Restore
import androidx.compose.material.icons.rounded.Search
import androidx.compose.material.icons.rounded.Shuffle
import androidx.compose.material3.DropdownMenu
import androidx.compose.material3.DropdownMenuItem
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.unit.dp
import org.koin.compose.viewmodel.koinViewModel
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import com.crazyman28.musicapp.data.db.SongEntity
import com.crazyman28.musicapp.ui.common.displayTitle
import com.crazyman28.musicapp.data.model.PlaylistSummary
import com.crazyman28.musicapp.data.settings.LibrarySort
import com.crazyman28.musicapp.ui.common.LocalNotificationPermission
import com.crazyman28.musicapp.ui.common.rememberOpenDocumentPicker
import com.crazyman28.musicapp.ui.common.SongActionsHost
import com.crazyman28.musicapp.ui.common.SongActionsViewModel
import com.crazyman28.musicapp.ui.components.ActionSheet
import com.crazyman28.musicapp.ui.components.CircleIconButton
import com.crazyman28.musicapp.ui.components.EmptyState
import com.crazyman28.musicapp.ui.components.GradientButton
import com.crazyman28.musicapp.ui.components.GradientIconTile
import com.crazyman28.musicapp.ui.components.InfoBanner
import com.crazyman28.musicapp.ui.components.LargeHeader
import com.crazyman28.musicapp.ui.components.NameDialog
import com.crazyman28.musicapp.ui.components.PillChip
import com.crazyman28.musicapp.ui.components.SectionHeader
import com.crazyman28.musicapp.ui.components.SheetAction
import com.crazyman28.musicapp.ui.components.SkeletonList
import com.crazyman28.musicapp.ui.components.SongRow
import com.crazyman28.musicapp.ui.components.TonalButton
import com.crazyman28.musicapp.ui.components.formatDuration
import com.crazyman28.musicapp.ui.components.songCountLabel
import com.crazyman28.musicapp.ui.components.pressable
import com.crazyman28.musicapp.ui.shell.LocalAppNavigator
import com.crazyman28.musicapp.ui.shell.LocalBottomChromePadding
import com.crazyman28.musicapp.ui.shell.LocalShellContentWidth
import com.crazyman28.musicapp.ui.shell.LocalSnackbarHost
import com.crazyman28.musicapp.ui.shell.LocalWindowWidthClass
import com.crazyman28.musicapp.ui.shell.songListColumns
import com.crazyman28.musicapp.ui.theme.MusicTheme
import com.crazyman28.musicapp.ui.theme.Shapes
import com.crazyman28.musicapp.ui.theme.Sizes
import com.crazyman28.musicapp.ui.theme.Spacing

@Composable
fun LibraryScreen(
    modifier: Modifier = Modifier,
    viewModel: LibraryViewModel = koinViewModel(),
    songActionsViewModel: SongActionsViewModel = koinViewModel(),
) {
    val navigator = LocalAppNavigator.current
    val playlists by viewModel.playlists.collectAsStateWithLifecycle()
    val songs by viewModel.sortedSongs.collectAsStateWithLifecycle()
    val artists by viewModel.artists.collectAsStateWithLifecycle()
    val downloads by viewModel.downloads.collectAsStateWithLifecycle()
    val sort by viewModel.sort.collectAsStateWithLifecycle()
    val view by viewModel.view.collectAsStateWithLifecycle()
    val playback by viewModel.playback.collectAsStateWithLifecycle()
    val importStatus by viewModel.importStatus.collectAsStateWithLifecycle()
    val isReadingUpload by viewModel.isReadingUpload.collectAsStateWithLifecycle()
    val uploadError by viewModel.uploadError.collectAsStateWithLifecycle()
    val bottomPadding = LocalBottomChromePadding.current
    // A wide desktop window lays songs out in columns; phones always get one.
    val songColumns = songListColumns(LocalWindowWidthClass.current, LocalShellContentWidth.current)

    // Spotify "Download your data" ZIP or a playlist CSV - any type, the parser sniffs the content.
    val pickSpotifyFile = rememberOpenDocumentPicker { fileRef ->
        if (fileRef != null) viewModel.importSpotifyFile(fileRef)
    }
    val notifications = LocalNotificationPermission.current
    val snackbar = LocalSnackbarHost.current
    LaunchedEffect(viewModel) { viewModel.messages.collect { snackbar.showSnackbar(it) } }

    fun startSpotifyImport() {
        notifications?.requestIfNeeded()
        viewModel.dismissUploadError()
        pickSpotifyFile.launch(listOf("*/*"))
    }

    val pickBackupFile = rememberOpenDocumentPicker { fileRef ->
        if (fileRef != null) {
            notifications?.requestIfNeeded()
            viewModel.importBackup(fileRef)
        }
    }

    var showCreateMenu by remember { mutableStateOf(false) }
    var showNewPlaylist by remember { mutableStateOf(false) }
    var actionSong by remember { mutableStateOf<SongEntity?>(null) }

    val songList = songs
    val libraryEmpty = songList != null && songList.isEmpty() && playlists.isEmpty() && downloads.isEmpty() && importStatus == null
    val playableSongs = songList.orEmpty()

    LazyColumn(
        modifier = modifier.fillMaxSize(),
        contentPadding = PaddingValues(bottom = bottomPadding + Spacing.xl),
    ) {
        item(key = "header") {
            LargeHeader(
                title = "Library",
                subtitle = songList?.let { "${songCountLabel(it.size)} · ${playlists.size} playlists" },
            ) {
                CircleIconButton(Icons.Rounded.Search, "Search", onClick = { navigator.openSearch() })
                CircleIconButton(
                    Icons.Rounded.Add,
                    "Create",
                    onClick = { showCreateMenu = true },
                    filled = true,
                    container = MusicTheme.colors.accentSoft,
                    tint = MusicTheme.colors.accentSecondary,
                )
            }
        }

        if (!libraryEmpty) {
            item(key = "chips") {
                LazyRow(
                    contentPadding = PaddingValues(horizontal = Spacing.gutter),
                    horizontalArrangement = Arrangement.spacedBy(Spacing.sm),
                    modifier = Modifier.padding(vertical = Spacing.sm),
                ) {
                    items(LibraryView.entries) { v ->
                        PillChip(label = v.label, selected = view == v, onClick = { viewModel.setView(v) })
                    }
                }
            }
        }

        if (isReadingUpload || uploadError != null) {
            item(key = "upload-state") {
                InfoBanner(
                    text = uploadError ?: "Reading your Spotify file…",
                    icon = if (uploadError != null) Icons.Rounded.ErrorOutline else Icons.Rounded.FileUpload,
                    tint = if (uploadError != null) MusicTheme.colors.danger else MusicTheme.colors.accentSecondary,
                    modifier = Modifier.padding(horizontal = Spacing.gutter, vertical = Spacing.sm).animateItem(),
                    trailing = if (uploadError != null) {
                        { CircleIconButton(Icons.Rounded.Close, "Dismiss", onClick = viewModel::dismissUploadError, tint = MusicTheme.colors.textLow, iconSize = 18.dp) }
                    } else {
                        null
                    },
                )
            }
        }
        importStatus?.let { status ->
            item(key = "import") {
                ImportCard(
                    status = status,
                    onDismiss = { viewModel.dismissImport(status) },
                    modifier = Modifier.padding(horizontal = Spacing.gutter, vertical = Spacing.sm).fillMaxWidth().animateItem(),
                )
            }
        }

        if (downloads.isNotEmpty()) {
            item(key = "downloads-header") {
                val active = downloads.count { it.isActive }
                val failed = downloads.count { it.state == com.crazyman28.musicapp.data.model.DownloadState.FAILED }
                SectionHeader(
                    title = "Downloads",
                    subtitle = listOfNotNull(
                        if (active > 0) "$active in progress" else null,
                        if (failed > 0) "$failed failed" else null,
                    ).joinToString(" · ").ifBlank { null },
                    actionLabel = if (failed > 0) "Clear failed" else null,
                    onAction = viewModel::clearFinishedDownloads,
                    modifier = Modifier.animateItem(),
                )
            }
            item(key = "downloads") {
                if (downloads.size == 1) {
                    val item = downloads.first()
                    DownloadCard(
                        item = item,
                        onCancel = { viewModel.cancelDownload(item) },
                        onRetry = { viewModel.retryDownload(item) },
                        onDismiss = { viewModel.dismissDownload(item) },
                        onPlay = { viewModel.playDownloaded(item) },
                        modifier = Modifier.padding(horizontal = Spacing.gutter).fillMaxWidth().animateItem(),
                    )
                } else {
                    LazyRow(
                        contentPadding = PaddingValues(horizontal = Spacing.gutter),
                        horizontalArrangement = Arrangement.spacedBy(Spacing.md),
                        modifier = Modifier.animateItem(),
                    ) {
                        items(downloads, key = { it.workId }) { item ->
                            DownloadCard(
                                item = item,
                                onCancel = { viewModel.cancelDownload(item) },
                                onRetry = { viewModel.retryDownload(item) },
                                onDismiss = { viewModel.dismissDownload(item) },
                                onPlay = { viewModel.playDownloaded(item) },
                                modifier = Modifier.fillParentMaxWidth(0.8f).widthIn(max = 360.dp).animateItem(),
                            )
                        }
                    }
                }
            }
        }

        when {
            songList == null -> item(key = "loading") { SkeletonList(count = 6, modifier = Modifier.padding(top = Spacing.lg)) }
            libraryEmpty -> item(key = "empty") {
                EmptyState(
                    icon = Icons.Rounded.LibraryMusic,
                    title = "Your library is empty",
                    message = "Describe a vibe to the AI or search for a song - downloads land here, ready to play offline.",
                    actionLabel = "Discover with AI",
                    actionIcon = Icons.Rounded.AutoAwesome,
                    onAction = { navigator.openAi() },
                    secondaryActions = {
                        TonalButton(text = "Search", icon = Icons.Rounded.Search, onClick = { navigator.openSearch() })
                        TonalButton(text = "Import Spotify", icon = Icons.Rounded.FileUpload, onClick = ::startSpotifyImport)
                    },
                )
            }
            else -> when (view) {
                LibraryView.ALL -> allView(
                    playlists = playlists,
                    songs = playableSongs,
                    sort = sort,
                    currentSongId = playback.songId,
                    isPlaying = playback.isPlaying,
                    onOpenPlaylist = navigator::openPlaylist,
                    onNewPlaylist = { showNewPlaylist = true },
                    onSeeAllPlaylists = { viewModel.setView(LibraryView.PLAYLISTS) },
                    onSort = viewModel::setSort,
                    onPlay = viewModel::playSong,
                    onPlayAll = viewModel::playAll,
                    onShuffle = viewModel::shuffleAll,
                    onSongActions = { actionSong = it },
                    onDiscover = { navigator.openAi() },
                    songColumns = songColumns,
                )
                LibraryView.PLAYLISTS -> {
                    item(key = "grid-header") { SectionHeader(title = "Playlists", subtitle = "${playlists.size} playlists") }
                    playlistGrid(
                    playlists = playlists,
                    onOpenPlaylist = navigator::openPlaylist,
                        onNewPlaylist = { showNewPlaylist = true },
                    )
                }
                LibraryView.ARTISTS -> {
                    item(key = "artists-header") { SectionHeader(title = "Artists", subtitle = if (artists.isEmpty()) null else "${artists.size} artists") }
                    if (artists.isEmpty()) {
                        item(key = "artists-empty") {
                            EmptyState(
                                icon = Icons.Rounded.Person,
                                title = "No artists yet",
                                message = "Artists appear here as you download songs.",
                                compact = true,
                            )
                        }
                    }
                    items(artists, key = { "artist-${it.name}" }) { artist ->
                        ArtistRow(artist = artist, onClick = { navigator.openArtist(artist.name) }, modifier = Modifier.animateItem())
                    }
                }
            }
        }
    }

    if (showCreateMenu) {
        ActionSheet(
            title = "Create",
            subtitle = "Start a playlist or find new music",
            artworkUrl = null,
            headerArtwork = {
                GradientIconTile(Icons.Rounded.Add, MusicTheme.colors.accentGradient, Modifier.size(56.dp), shape = Shapes.artworkSmall)
            },
            actions = listOf(
                SheetAction("New playlist", Icons.AutoMirrored.Rounded.PlaylistAdd) { showNewPlaylist = true },
                SheetAction("Discover songs with AI", Icons.Rounded.AutoAwesome) { navigator.openAi() },
                SheetAction("Search for a song", Icons.Rounded.Search) { navigator.openSearch() },
                SheetAction("Import from Spotify (ZIP or CSV)", Icons.Rounded.FileUpload) { startSpotifyImport() },
                SheetAction("Import library backup", Icons.Rounded.Restore) {
                    pickBackupFile.launch(listOf("application/json", "text/plain", "application/octet-stream"))
                },
            ),
            onDismiss = { showCreateMenu = false },
        )
    }

    if (showNewPlaylist) {
        NameDialog(
            title = "New playlist",
            confirmLabel = "Create",
            onConfirm = { name ->
                showNewPlaylist = false
                viewModel.createPlaylist(name) { id -> navigator.openPlaylist(id) }
            },
            onDismiss = { showNewPlaylist = false },
        )
    }

    SongActionsHost(
        viewModel = songActionsViewModel,
        song = actionSong,
        onDismiss = { actionSong = null },
    )
}

private fun LazyListScope.allView(
    playlists: List<PlaylistSummary>,
    songs: List<SongEntity>,
    sort: LibrarySort,
    currentSongId: Long?,
    isPlaying: Boolean,
    onOpenPlaylist: (Long) -> Unit,
    onNewPlaylist: () -> Unit,
    onSeeAllPlaylists: () -> Unit,
    onSort: (LibrarySort) -> Unit,
    onPlay: (SongEntity) -> Unit,
    onPlayAll: () -> Unit,
    onShuffle: () -> Unit,
    onSongActions: (SongEntity) -> Unit,
    onDiscover: () -> Unit,
    songColumns: Int = 1,
) {
    item(key = "playlists-header") {
        SectionHeader(
            title = "Playlists",
            actionLabel = if (playlists.size > 3) "See all" else null,
            onAction = onSeeAllPlaylists,
            modifier = Modifier.animateItem(),
        )
    }
    item(key = "playlists-row") {
        LazyRow(
            contentPadding = PaddingValues(horizontal = Spacing.gutter),
            horizontalArrangement = Arrangement.spacedBy(Spacing.lg),
            modifier = Modifier.animateItem(),
        ) {
            item(key = "new") { NewPlaylistTile(onClick = onNewPlaylist, modifier = Modifier.width(Sizes.playlistTile)) }
            items(playlists, key = { it.id }) { playlist ->
                PlaylistTile(
                    playlist = playlist,
                    onClick = { onOpenPlaylist(playlist.id) },
                    modifier = Modifier.width(Sizes.playlistTile).animateItem(),
                )
            }
        }
    }

    item(key = "songs-header") {
        SectionHeader(
            title = "Songs",
            subtitle = songs.takeIf { it.isNotEmpty() }?.let { list ->
                val total = list.sumOf { it.durationMs }
                songCountLabel(list.size) + if (total > 0) " · ${formatDuration(total)}" else ""
            },
            trailing = { if (songs.isNotEmpty()) SortMenu(sort = sort, onSort = onSort) },
            modifier = Modifier.animateItem(),
        )
    }
    if (songs.isEmpty()) {
        item(key = "songs-empty") {
            EmptyState(
                icon = Icons.Rounded.MusicNote,
                title = "No songs yet",
                message = "Your downloads will show up here.",
                actionLabel = "Find music",
                onAction = onDiscover,
                compact = true,
            )
        }
    } else {
        item(key = "play-buttons") {
            Row(
                Modifier.fillMaxWidth().padding(horizontal = Spacing.gutter, vertical = Spacing.sm).animateItem(),
                horizontalArrangement = Arrangement.spacedBy(Spacing.md),
            ) {
                GradientButton(text = "Play", icon = Icons.Rounded.PlayArrow, onClick = onPlayAll, modifier = Modifier.weight(1f))
                TonalButton(text = "Shuffle", icon = Icons.Rounded.Shuffle, onClick = onShuffle, modifier = Modifier.weight(1f))
            }
        }
        if (songColumns <= 1) {
            items(songs, key = { "song-${it.id}" }) { song ->
                SongRow(
                    title = song.displayTitle,
                    subtitle = song.artist.ifBlank { "Unknown artist" },
                    artworkUrl = song.thumbnailUrl,
                    meta = song.durationMs.takeIf { it > 0 }?.let(::formatDuration),
                    isCurrent = song.id == currentSongId,
                    isPlaying = isPlaying,
                    onClick = { onPlay(song) },
                    onLongClick = { onSongActions(song) },
                    onMoreClick = { onSongActions(song) },
                    modifier = Modifier.animateItem(),
                )
            }
        } else {
            items(songs.chunked(songColumns), key = { row -> "songs-${row.first().id}" }) { row ->
                Row(Modifier.fillMaxWidth().padding(horizontal = Spacing.sm).animateItem()) {
                    row.forEach { song ->
                        SongRow(
                            title = song.displayTitle,
                            subtitle = song.artist.ifBlank { "Unknown artist" },
                            artworkUrl = song.thumbnailUrl,
                            meta = song.durationMs.takeIf { it > 0 }?.let(::formatDuration),
                            isCurrent = song.id == currentSongId,
                            isPlaying = isPlaying,
                            onClick = { onPlay(song) },
                            onLongClick = { onSongActions(song) },
                            onMoreClick = { onSongActions(song) },
                            modifier = Modifier.weight(1f),
                        )
                    }
                    repeat(songColumns - row.size) { Spacer(Modifier.weight(1f)) }
                }
            }
        }
    }
}

private fun LazyListScope.playlistGrid(
    playlists: List<PlaylistSummary>,
    onOpenPlaylist: (Long) -> Unit,
    onNewPlaylist: () -> Unit,
) {
    item(key = "grid") {
        // Column count adapts to width: 2 on phones, more on tablets / landscape.
        BoxWithConstraints(Modifier.fillMaxWidth().padding(horizontal = Spacing.gutter, vertical = Spacing.md)) {
            val columns = (maxWidth / 170.dp).toInt().coerceIn(2, 8)
            val cells: List<PlaylistSummary?> = listOf<PlaylistSummary?>(null) + playlists
            androidx.compose.foundation.layout.Column(verticalArrangement = Arrangement.spacedBy(Spacing.xl)) {
                cells.chunked(columns).forEach { rowCells ->
                    Row(horizontalArrangement = Arrangement.spacedBy(Spacing.lg)) {
                        rowCells.forEach { cell ->
                            if (cell == null) {
                                NewPlaylistTile(onClick = onNewPlaylist, modifier = Modifier.weight(1f))
                            } else {
                                PlaylistTile(playlist = cell, onClick = { onOpenPlaylist(cell.id) }, modifier = Modifier.weight(1f))
                            }
                        }
                        repeat(columns - rowCells.size) { Spacer(Modifier.weight(1f)) }
                    }
                }
            }
        }
    }
}

@Composable
private fun SortMenu(sort: LibrarySort, onSort: (LibrarySort) -> Unit) {
    var expanded by remember { mutableStateOf(false) }
    val colors = MusicTheme.colors
    androidx.compose.foundation.layout.Box {
        Row(
            Modifier
                .clip(Shapes.pill)
                .pressable(onClick = { expanded = true }, onClickLabel = "Change sort order")
                .padding(horizontal = Spacing.md, vertical = Spacing.md),
            verticalAlignment = Alignment.CenterVertically,
        ) {
            Icon(Icons.AutoMirrored.Rounded.Sort, contentDescription = null, tint = colors.textMedium, modifier = Modifier.size(18.dp))
            Spacer(Modifier.width(6.dp))
            Text(sort.label, style = MaterialTheme.typography.labelLarge, color = colors.textMedium)
        }
        DropdownMenu(
            expanded = expanded,
            onDismissRequest = { expanded = false },
            containerColor = colors.surfaceRaised,
            shape = Shapes.input,
        ) {
            LibrarySort.entries.forEach { option ->
                DropdownMenuItem(
                    text = { Text(option.label, color = colors.textHigh) },
                    trailingIcon = { if (option == sort) Icon(Icons.Rounded.Check, contentDescription = "Selected", tint = colors.accentSecondary) },
                    onClick = {
                        onSort(option)
                        expanded = false
                    },
                )
            }
        }
    }
}
