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
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.statusBarsPadding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.LazyRow
import androidx.compose.foundation.lazy.itemsIndexed
import androidx.compose.foundation.lazy.items
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.rounded.CloudDownload
import androidx.compose.material.icons.rounded.LibraryMusic
import androidx.compose.material.icons.rounded.SearchOff
import androidx.compose.material.icons.rounded.Verified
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
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.core.content.ContextCompat
import androidx.hilt.navigation.compose.hiltViewModel
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import com.crazyman28.musicapp.data.model.CandidateSource
import com.crazyman28.musicapp.data.model.SongCandidate
import com.crazyman28.musicapp.ui.common.Availability
import com.crazyman28.musicapp.ui.common.availabilityOf
import com.crazyman28.musicapp.ui.components.Artwork
import com.crazyman28.musicapp.ui.components.DetailTopBar
import com.crazyman28.musicapp.ui.components.EmptyState
import com.crazyman28.musicapp.ui.components.ErrorState
import com.crazyman28.musicapp.ui.components.GradientButton
import com.crazyman28.musicapp.ui.components.PillChip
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

    // "Save to" target; initialised once playlists load, then user-controlled.
    var targetChosen by remember { mutableStateOf(false) }
    var targetPlaylistId by remember { mutableStateOf<Long?>(null) }
    LaunchedEffect(playlists) {
        if (!targetChosen) targetPlaylistId = viewModel.initialTargetPlaylistId(playlists)
    }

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
        viewModel.confirmDownload(candidate, targetPlaylistId = targetPlaylistId)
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
            item(key = "target") {
                SectionHeader(title = "Save to", subtitle = "Downloads always land in your library")
                LazyRow(contentPadding = PaddingValues(horizontal = Spacing.gutter), horizontalArrangement = Arrangement.spacedBy(Spacing.sm)) {
                    item {
                        PillChip(
                            "Library only",
                            selected = targetPlaylistId == null,
                            icon = Icons.Rounded.LibraryMusic,
                            onClick = { targetChosen = true; targetPlaylistId = null },
                        )
                    }
                    items(playlists, key = { it.id }) { p ->
                        PillChip(p.name, selected = targetPlaylistId == p.id, onClick = { targetChosen = true; targetPlaylistId = p.id })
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
                    if (best) Modifier.background(Brush.linearGradient(listOf(colors.accent.copy(alpha = 0.18f), colors.surface))).border(1.dp, colors.accent.copy(alpha = 0.4f), Shapes.card)
                    else Modifier.background(colors.surface),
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
                }
                Text(candidate.title, style = MaterialTheme.typography.titleSmall, color = colors.textHigh, maxLines = 2, overflow = TextOverflow.Ellipsis)
                Text(
                    listOfNotNull(
                        candidate.channelName.ifBlank { null },
                        candidate.durationSec?.let { formatDuration(it * 1000) },
                        if (candidate.source == CandidateSource.NEWPIPE) "on-device search" else null,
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
