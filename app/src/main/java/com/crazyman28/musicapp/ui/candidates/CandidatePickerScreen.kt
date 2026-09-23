package com.crazyman28.musicapp.ui.candidates

import android.Manifest
import android.os.Build
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.animation.AnimatedVisibility
import androidx.compose.animation.core.tween
import androidx.compose.animation.fadeIn
import androidx.compose.animation.slideInVertically
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.aspectRatio
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.navigationBarsPadding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.statusBarsPadding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.itemsIndexed
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.rounded.QueueMusic
import androidx.compose.material.icons.rounded.Add
import androidx.compose.material.icons.rounded.CloudDownload
import androidx.compose.material.icons.rounded.LibraryMusic
import androidx.compose.material.icons.rounded.SearchOff
import androidx.compose.material.icons.rounded.Verified
import androidx.compose.material3.BottomSheetDefaults
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.ModalBottomSheet
import androidx.compose.material3.rememberModalBottomSheetState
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
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.core.content.ContextCompat
import androidx.hilt.navigation.compose.hiltViewModel
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import com.crazyman28.musicapp.data.db.PlaylistEntity
import com.crazyman28.musicapp.data.model.SongCandidate
import com.crazyman28.musicapp.data.ranking.JunkFilter
import com.crazyman28.musicapp.ui.common.Availability
import com.crazyman28.musicapp.ui.common.availabilityOf
import com.crazyman28.musicapp.ui.components.Artwork
import com.crazyman28.musicapp.ui.components.DetailTopBar
import com.crazyman28.musicapp.ui.components.EmptyState
import com.crazyman28.musicapp.ui.components.ErrorState
import com.crazyman28.musicapp.ui.components.GradientButton
import com.crazyman28.musicapp.ui.components.NameDialog
import com.crazyman28.musicapp.ui.components.SectionHeader
import com.crazyman28.musicapp.ui.components.SkeletonList
import com.crazyman28.musicapp.ui.components.StatusBadge
import com.crazyman28.musicapp.ui.components.TonalButton
import com.crazyman28.musicapp.ui.components.accentGlow
import com.crazyman28.musicapp.ui.components.formatDuration
import com.crazyman28.musicapp.ui.components.pressable
import com.crazyman28.musicapp.ui.shell.LocalBottomChromePadding
import com.crazyman28.musicapp.ui.theme.EyebrowStyle
import com.crazyman28.musicapp.ui.theme.MusicTheme
import com.crazyman28.musicapp.ui.theme.Shapes
import com.crazyman28.musicapp.ui.theme.Spacing

@Composable
fun CandidatePickerScreen(
    onBack: () -> Unit,
    onDownloadStarted: () -> Unit,
    modifier: Modifier = Modifier,
    viewModel: CandidatePickerViewModel = hiltViewModel(),
) {
    val uiState by viewModel.uiState.collectAsStateWithLifecycle()
    val playlists by viewModel.playlists.collectAsStateWithLifecycle()
    val songsByVideo by viewModel.songsByVideo.collectAsStateWithLifecycle()
    val downloadsByVideo by viewModel.downloadsByVideo.collectAsStateWithLifecycle()
    val context = LocalContext.current
    val colors = MusicTheme.colors

    val notificationPermissionLauncher = rememberLauncherForActivityResult(
        ActivityResultContracts.RequestPermission(),
    ) { /* proceed regardless; download still runs, just without a visible progress notification */ }

    LaunchedEffect(uiState.enqueuedVideoId) {
        if (uiState.enqueuedVideoId != null) onDownloadStarted()
    }

    fun requestDownload(candidate: SongCandidate) {
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU) {
            val granted = ContextCompat.checkSelfPermission(context, Manifest.permission.POST_NOTIFICATIONS)
            if (granted != android.content.pm.PackageManager.PERMISSION_GRANTED) {
                notificationPermissionLauncher.launch(Manifest.permission.POST_NOTIFICATIONS)
            }
        }
        // Where it goes is an explicit choice every time (sheet below), never a silent default.
        viewModel.requestDownload(candidate)
    }

    Box(modifier.fillMaxSize()) {
        LazyColumn(
            modifier = Modifier.fillMaxSize(),
            contentPadding = PaddingValues(bottom = LocalBottomChromePadding.current + Spacing.xl),
        ) {
            item(key = "header") {
                Column(
                    Modifier
                        .fillMaxWidth()
                        .accentGlow(colors.accentGlow.copy(alpha = 0.3f), centerFraction = Offset(0.2f, 0f))
                        .statusBarsPadding()
                        .padding(top = 56.dp, start = Spacing.gutter, end = Spacing.gutter, bottom = Spacing.sm),
                ) {
                    Text("PICK THE RIGHT ONE", style = EyebrowStyle, color = colors.accentSecondary)
                    Spacer(Modifier.height(Spacing.xs))
                    val query = uiState.query
                    Text(
                        query?.title?.let { "“$it”" } ?: "Choose a version",
                        style = MaterialTheme.typography.headlineMedium,
                        color = colors.textHigh,
                        maxLines = 2,
                        overflow = TextOverflow.Ellipsis,
                    )
                    if (query != null && query.artist.isNotBlank()) {
                        Text(query.artist, style = MaterialTheme.typography.titleMedium, color = colors.textMedium)
                    }
                    if (query != null && query.alternates.isNotEmpty()) {
                        Spacer(Modifier.height(Spacing.xs))
                        Text(
                            "Also considered: " + query.alternates.joinToString { "${it.title}${if (it.artist.isNotBlank()) " – ${it.artist}" else ""}" },
                            style = MaterialTheme.typography.bodySmall,
                            color = colors.textLow,
                            maxLines = 2,
                            overflow = TextOverflow.Ellipsis,
                        )
                    }
                }
            }
            when {
                uiState.isSearching -> item(key = "loading") {
                    Column {
                        SectionHeader(title = "Searching…")
                        SkeletonList(count = 5)
                    }
                }
                uiState.errorMessage != null && uiState.candidates.isEmpty() -> item(key = "error") {
                    if (uiState.errorMessage?.startsWith("No results") == true) {
                        EmptyState(icon = Icons.Rounded.SearchOff, title = "No matches", message = uiState.errorMessage.orEmpty(), actionLabel = "Go back", onAction = onBack)
                    } else {
                        ErrorState(message = uiState.errorMessage.orEmpty(), onRetry = viewModel::retry)
                    }
                }
                uiState.candidates.isEmpty() && uiState.query == null -> item(key = "nothing") {
                    EmptyState(icon = Icons.Rounded.SearchOff, title = "Nothing to pick", message = "Start a search or ask the AI for a song first.", actionLabel = "Go back", onAction = onBack)
                }
                else -> {
                    item(key = "results-header") { SectionHeader(title = "Best matches", subtitle = "Ranked for official audio from the artist") }
                    itemsIndexed(uiState.candidates, key = { _, c -> c.videoId }) { index, candidate ->
                        val availability = availabilityOf(candidate.videoId, songsByVideo, downloadsByVideo)
                        CandidateRow(
                            index = index,
                            candidate = candidate,
                            best = index == 0,
                            availability = availability,
                            onSelect = { requestDownload(candidate) },
                        )
                    }
                }
            }
        }
        DetailTopBar(title = uiState.query?.title ?: "Pick a version", collapsedFraction = 0f, onBack = onBack)
    }

    uiState.pendingDownload?.let { candidate ->
        SaveToSheet(
            candidate = candidate,
            playlists = playlists,
            lastUsedPlaylistId = viewModel.lastUsedPlaylistId,
            onLibraryOnly = { viewModel.confirmDownload(targetPlaylistId = null) },
            onPlaylist = { viewModel.confirmDownload(targetPlaylistId = it) },
            onNewPlaylist = { name -> viewModel.createPlaylist(name) { id -> viewModel.confirmDownload(targetPlaylistId = id) } },
            onDismiss = viewModel::dismissDownloadDialog,
        )
    }
}

/** "Add to…" choice shown on every download: library only, an existing playlist, or a new one. */
@OptIn(ExperimentalMaterial3Api::class)
@Composable
private fun SaveToSheet(
    candidate: SongCandidate,
    playlists: List<PlaylistEntity>,
    lastUsedPlaylistId: Long?,
    onLibraryOnly: () -> Unit,
    onPlaylist: (Long) -> Unit,
    onNewPlaylist: (String) -> Unit,
    onDismiss: () -> Unit,
) {
    val colors = MusicTheme.colors
    var showNew by remember { mutableStateOf(false) }
    ModalBottomSheet(
        onDismissRequest = onDismiss,
        sheetState = rememberModalBottomSheetState(skipPartiallyExpanded = true),
        containerColor = colors.surface,
        shape = Shapes.sheet,
        dragHandle = { BottomSheetDefaults.DragHandle(color = colors.textLow) },
    ) {
        Column(Modifier.navigationBarsPadding().verticalScroll(rememberScrollState()).padding(bottom = Spacing.md)) {
            Row(Modifier.padding(horizontal = Spacing.gutter, vertical = Spacing.sm), verticalAlignment = Alignment.CenterVertically) {
                Artwork(url = candidate.thumbnailUrl, seed = candidate.title, size = 52.dp)
                Spacer(Modifier.width(Spacing.md))
                Column(Modifier.weight(1f)) {
                    Text("Save to…", style = MaterialTheme.typography.titleLarge, color = colors.textHigh)
                    Text(candidate.title, style = MaterialTheme.typography.bodySmall, color = colors.textMedium, maxLines = 1, overflow = TextOverflow.Ellipsis)
                }
            }
            SaveOption(Icons.Rounded.LibraryMusic, "Library only", "Just download it", onClick = onLibraryOnly)
            SaveOption(Icons.Rounded.Add, "New playlist…", null, onClick = { showNew = true })
            playlists.forEach { p ->
                SaveOption(
                    icon = Icons.AutoMirrored.Rounded.QueueMusic,
                    title = p.name,
                    subtitle = if (p.id == lastUsedPlaylistId) "Last used" else null,
                    onClick = { onPlaylist(p.id) },
                )
            }
        }
    }
    if (showNew) {
        NameDialog(
            title = "New playlist",
            confirmLabel = "Create & download",
            onConfirm = { name ->
                showNew = false
                onNewPlaylist(name)
            },
            onDismiss = { showNew = false },
        )
    }
}

@Composable
private fun SaveOption(icon: ImageVector, title: String, subtitle: String?, onClick: () -> Unit) {
    val colors = MusicTheme.colors
    Row(
        Modifier.fillMaxWidth().heightIn(min = 56.dp).pressable(onClick = onClick, pressedScale = 0.99f).padding(horizontal = Spacing.gutter, vertical = Spacing.sm),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Box(Modifier.size(40.dp).clip(Shapes.artworkSmall).background(colors.accentSoft), contentAlignment = Alignment.Center) {
            Icon(icon, contentDescription = null, tint = colors.accentSecondary)
        }
        Spacer(Modifier.width(Spacing.md))
        Column(Modifier.weight(1f)) {
            Text(title, style = MaterialTheme.typography.titleMedium, color = colors.textHigh, maxLines = 1, overflow = TextOverflow.Ellipsis)
            subtitle?.let { Text(it, style = MaterialTheme.typography.bodySmall, color = colors.textMedium) }
        }
    }
}

@Composable
private fun CandidateRow(
    index: Int,
    candidate: SongCandidate,
    best: Boolean,
    availability: Availability,
    onSelect: () -> Unit,
) {
    val colors = MusicTheme.colors
    var visible by remember { mutableStateOf(false) }
    LaunchedEffect(Unit) { visible = true }
    AnimatedVisibility(
        visible,
        enter = fadeIn(tween(260, delayMillis = index * 50)) + slideInVertically(tween(300, delayMillis = index * 50)) { it / 4 },
    ) {
        Row(
            Modifier
                .padding(horizontal = Spacing.gutter, vertical = Spacing.xs)
                .fillMaxWidth()
                .clip(Shapes.card)
                .then(
                    // Only the top pick gets a container; the alternatives are plain rows.
                    if (best) Modifier.background(Brush.linearGradient(listOf(colors.accent.copy(alpha = 0.18f), colors.surface)))
                    else Modifier,
                )
                .pressable(onClick = onSelect, enabled = availability == Availability.Remote || availability is Availability.Failed, pressedScale = 0.98f, onClickLabel = "Download this version")
                .padding(Spacing.md),
            verticalAlignment = Alignment.CenterVertically,
        ) {
            Artwork(url = candidate.thumbnailUrl, seed = candidate.title, modifier = Modifier.width(96.dp).aspectRatio(16f / 9f))
            Spacer(Modifier.width(Spacing.md))
            Column(Modifier.weight(1f)) {
                if (best) {
                    StatusBadge(text = "Best match", color = colors.accentSecondary, icon = Icons.Rounded.Verified)
                    Spacer(Modifier.height(4.dp))
                } else if (JunkFilter.isLikelyCompilation(candidate)) {
                    StatusBadge(text = "Mix · plays as one track", color = colors.warning)
                    Spacer(Modifier.height(4.dp))
                }
                Text(candidate.title, style = MaterialTheme.typography.titleSmall, color = colors.textHigh, maxLines = 2, overflow = TextOverflow.Ellipsis)
                Text(
                    listOfNotNull(
                        candidate.channelName.ifBlank { null },
                        candidate.durationSec?.let { formatDuration(it * 1000) },
                    ).joinToString(" · "),
                    style = MaterialTheme.typography.bodySmall,
                    color = colors.textMedium,
                    maxLines = 1,
                    overflow = TextOverflow.Ellipsis,
                )
            }
            Spacer(Modifier.width(Spacing.sm))
            when (availability) {
                is Availability.InLibrary -> StatusBadge("In library", colors.success)
                is Availability.Downloading -> StatusBadge("Downloading", colors.accentSecondary)
                else -> if (best) {
                    GradientButton(text = "Get", icon = Icons.Rounded.CloudDownload, onClick = onSelect, contentPadding = PaddingValues(horizontal = Spacing.lg, vertical = Spacing.sm))
                } else {
                    TonalButton(text = "Get", onClick = onSelect, contentPadding = PaddingValues(horizontal = Spacing.lg, vertical = Spacing.sm))
                }
            }
        }
    }
}
