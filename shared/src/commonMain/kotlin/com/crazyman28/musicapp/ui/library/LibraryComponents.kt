package com.crazyman28.musicapp.ui.library

import androidx.compose.animation.AnimatedContent
import androidx.compose.animation.animateColorAsState
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.animation.togetherWith
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.aspectRatio
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.rounded.Add
import androidx.compose.material.icons.rounded.CheckCircle
import androidx.compose.material.icons.rounded.Close
import androidx.compose.material.icons.rounded.ErrorOutline
import androidx.compose.material.icons.rounded.Favorite
import androidx.compose.material.icons.rounded.Refresh
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.semantics.stateDescription
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import com.crazyman28.musicapp.data.model.DownloadItem
import com.crazyman28.musicapp.data.model.DownloadState
import com.crazyman28.musicapp.data.model.PlaylistSummary
import com.crazyman28.musicapp.ui.common.SongTitles
import com.crazyman28.musicapp.ui.components.Artwork
import com.crazyman28.musicapp.ui.components.ArtworkMosaic
import com.crazyman28.musicapp.ui.components.CircleIconButton
import com.crazyman28.musicapp.ui.components.GradientIconTile
import com.crazyman28.musicapp.ui.components.GradientProgressBar
import com.crazyman28.musicapp.ui.components.ProgressRing
import com.crazyman28.musicapp.ui.components.pressable
import com.crazyman28.musicapp.ui.components.songCountLabel
import com.crazyman28.musicapp.ui.theme.MediaColors
import com.crazyman28.musicapp.ui.theme.MusicTheme
import com.crazyman28.musicapp.ui.theme.Shapes
import com.crazyman28.musicapp.ui.theme.Spacing

/** Brush for the "Liked Songs" cover. */
@Composable
fun likedBrush(): Brush = Brush.linearGradient(listOf(MusicTheme.colors.accent, MediaColors.LikedPink))

/** Square playlist cover (mosaic, or gradient heart for Liked Songs) with name + count below. */
@Composable
fun PlaylistTile(
    playlist: PlaylistSummary,
    onClick: () -> Unit,
    modifier: Modifier = Modifier,
    onLongClick: (() -> Unit)? = null,
) {
    val colors = MusicTheme.colors
    Column(
        modifier.pressable(onClick = onClick, onLongClick = onLongClick, onClickLabel = "Open playlist", showRipple = false),
    ) {
        PlaylistCover(playlist, Modifier.fillMaxWidth())
        Spacer(Modifier.height(Spacing.sm))
        Text(playlist.name, style = MaterialTheme.typography.titleSmall, color = colors.textHigh, maxLines = 1, overflow = TextOverflow.Ellipsis)
        Text(
            if (playlist.isLiked) "Playlist · ${songCountLabel(playlist.songCount)}" else songCountLabel(playlist.songCount),
            style = MaterialTheme.typography.bodySmall,
            color = colors.textMedium,
            maxLines = 1,
        )
    }
}

@Composable
fun PlaylistCover(playlist: PlaylistSummary, modifier: Modifier = Modifier) {
    if (playlist.isLiked) {
        GradientIconTile(Icons.Rounded.Favorite, likedBrush(), modifier.aspectRatio(1f), shape = Shapes.artworkMedium, iconFraction = 0.36f)
    } else {
        ArtworkMosaic(urls = playlist.artworkUrls, seed = playlist.name, modifier = modifier, shape = Shapes.artworkMedium)
    }
}

/** Dashed "New playlist" tile that leads the playlist carousel. */
@Composable
fun NewPlaylistTile(onClick: () -> Unit, modifier: Modifier = Modifier) {
    val colors = MusicTheme.colors
    Column(modifier.pressable(onClick = onClick, onClickLabel = "Create playlist", showRipple = false)) {
        Box(
            Modifier
                .fillMaxWidth()
                .aspectRatio(1f)
                .clip(Shapes.artworkMedium)
                .background(colors.surface)
                .border(1.5.dp, colors.accent.copy(alpha = 0.35f), Shapes.artworkMedium),
            contentAlignment = Alignment.Center,
        ) {
            Box(Modifier.size(48.dp).clip(CircleShape).background(colors.accentSoft), contentAlignment = Alignment.Center) {
                Icon(Icons.Rounded.Add, contentDescription = null, tint = colors.accentSecondary)
            }
        }
        Spacer(Modifier.height(Spacing.sm))
        Text("New playlist", style = MaterialTheme.typography.titleSmall, color = colors.textHigh, maxLines = 1)
        Text("Create", style = MaterialTheme.typography.bodySmall, color = colors.textMedium, maxLines = 1)
    }
}

/**
 * Download card: artwork with a progress ring overlay, title/artist, live status and a gradient
 * bar. Morphs into a green "Added to library" state on completion before the list removes it.
 */
@Composable
fun DownloadCard(
    item: DownloadItem,
    onCancel: () -> Unit,
    onRetry: () -> Unit,
    onDismiss: () -> Unit,
    onPlay: () -> Unit,
    modifier: Modifier = Modifier,
) {
    val colors = MusicTheme.colors
    val done = item.state == DownloadState.DONE
    val failed = item.state == DownloadState.FAILED
    // No outline: state is carried by a soft tint instead of another border.
    val tint by animateColorAsState(
        when {
            done -> colors.success.copy(alpha = 0.10f)
            failed -> colors.danger.copy(alpha = 0.08f)
            else -> Color.Transparent
        },
        label = "dlTint",
    )
    val status = when (item.state) {
        DownloadState.QUEUED -> "Waiting in queue"
        DownloadState.PREPARING -> "Finding the best audio…"
        DownloadState.DOWNLOADING -> item.progress?.let { "Downloading · ${(it * 100).toInt()}%" } ?: "Downloading…"
        DownloadState.DONE -> "Added to your library"
        DownloadState.FAILED -> item.errorMessage?.let(::friendlyError) ?: "Download failed"
        DownloadState.CANCELLED -> "Cancelled"
    }
    Row(
        modifier
            .clip(Shapes.card)
            .background(colors.surface)
            .background(tint)
            .pressable(onClick = { if (done) onPlay() }, enabled = done, pressedScale = 0.98f)
            .semantics(mergeDescendants = true) { stateDescription = status }
            .padding(Spacing.md),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Box(Modifier.size(64.dp), contentAlignment = Alignment.Center) {
            Artwork(url = item.thumbnailUrl, seed = item.title, modifier = Modifier.fillMaxSize(), shape = Shapes.artworkSmall)
            Box(Modifier.fillMaxSize().clip(Shapes.artworkSmall).background(MusicTheme.colors.mediaScrim.copy(alpha = if (item.isActive) 0.45f else 0.25f)))
            AnimatedContent(
                targetState = item.state,
                transitionSpec = { fadeIn() togetherWith fadeOut() },
                label = "dlIcon",
            ) { state ->
                when (state) {
                    DownloadState.DONE -> Icon(Icons.Rounded.CheckCircle, contentDescription = null, tint = colors.success, modifier = Modifier.size(30.dp))
                    DownloadState.FAILED -> Icon(Icons.Rounded.ErrorOutline, contentDescription = null, tint = colors.danger, modifier = Modifier.size(28.dp))
                    else -> ProgressRing(
                        progress = if (state == DownloadState.DOWNLOADING) item.progress else null,
                        size = 40.dp,
                        trackColor = MusicTheme.colors.onMedia.copy(alpha = 0.2f),
                    )
                }
            }
        }
        Spacer(Modifier.width(Spacing.md))
        Column(Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(2.dp)) {
            Text(SongTitles.clean(item.title, item.artist), style = MaterialTheme.typography.titleSmall, color = colors.textHigh, maxLines = 1, overflow = TextOverflow.Ellipsis)
            Text(item.artist.ifBlank { "Unknown artist" }, style = MaterialTheme.typography.bodySmall, color = colors.textMedium, maxLines = 1, overflow = TextOverflow.Ellipsis)
            Text(
                status,
                style = MaterialTheme.typography.labelMedium,
                color = when {
                    done -> colors.success
                    failed -> colors.danger
                    else -> colors.accentSecondary
                },
                maxLines = 1,
                overflow = TextOverflow.Ellipsis,
            )
            if (item.isActive) {
                Spacer(Modifier.height(4.dp))
                GradientProgressBar(progress = if (item.state == DownloadState.DOWNLOADING) item.progress else null, height = 3.dp)
            }
        }
        Spacer(Modifier.width(Spacing.xs))
        when {
            item.isActive -> CircleIconButton(Icons.Rounded.Close, "Cancel download of ${item.title}", onClick = onCancel, tint = colors.textMedium, iconSize = 20.dp)
            failed -> Row {
                CircleIconButton(Icons.Rounded.Refresh, "Retry ${item.title}", onClick = onRetry, tint = colors.accentSecondary, iconSize = 22.dp)
                CircleIconButton(Icons.Rounded.Close, "Dismiss", onClick = onDismiss, tint = colors.textLow, iconSize = 20.dp)
            }
        }
    }
}

/** Keep error copy short on a card; the full message is still announced via stateDescription. */
private fun friendlyError(message: String): String = when {
    message.contains("HTTP", ignoreCase = true) -> "Couldn't download - tap retry"
    // Keep the missing class name visible - truncating after "NoClassDefFoundError:" hides the cause.
    message.contains("NoClassDefFoundError", ignoreCase = true) ->
        message.substringAfter("NoClassDefFoundError:")
            .trim()
            .removePrefix(":")
            .trim()
            .ifBlank { message }
            .let { detail -> "Missing runtime class: ${detail.take(48)}${if (detail.length > 48) "…" else ""}" }
    message.length > 60 -> message.take(57) + "…"
    else -> message
}

/** Circular artist avatar + name + count, used in the Artists view. */
@Composable
fun ArtistRow(artist: ArtistSummary, onClick: () -> Unit, modifier: Modifier = Modifier) {
    val colors = MusicTheme.colors
    Row(
        modifier.fillMaxWidth().pressable(onClick = onClick, pressedScale = 0.985f).padding(horizontal = Spacing.gutter, vertical = Spacing.sm),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Artwork(url = artist.artworkUrl, seed = artist.name, size = 56.dp, shape = CircleShape)
        Spacer(Modifier.width(Spacing.md))
        Column(Modifier.weight(1f)) {
            Text(artist.name, style = MaterialTheme.typography.titleMedium, color = colors.textHigh, maxLines = 1, overflow = TextOverflow.Ellipsis)
            Text("Artist · ${songCountLabel(artist.songCount)}", style = MaterialTheme.typography.bodySmall, color = colors.textMedium)
        }
    }
}

/**
 * Status card for a Spotify library import (running progress, result summary with the songs that
 * couldn't be matched, or an error). Finished cards can be dismissed.
 */
@Composable
fun ImportCard(
    status: ImportStatus,
    onDismiss: () -> Unit,
    modifier: Modifier = Modifier,
) {
    val colors = MusicTheme.colors
    var showMissing by rememberSaveable(status.id) { mutableStateOf(false) }
    val tint = when {
        status.isError -> colors.danger
        status.isRunning -> colors.accentSecondary
        else -> colors.success
    }
    Column(
        modifier
            .clip(Shapes.card)
            .background(Brush.linearGradient(listOf(tint.copy(alpha = 0.16f), colors.surface)))
            .border(1.dp, tint.copy(alpha = 0.3f), Shapes.card)
            .semantics(mergeDescendants = true) { stateDescription = status.message }
            .padding(Spacing.md),
    ) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            Box(Modifier.size(44.dp).clip(Shapes.artworkSmall).background(tint.copy(alpha = 0.18f)), contentAlignment = Alignment.Center) {
                when {
                    status.isRunning -> ProgressRing(progress = null, size = 30.dp)
                    status.isError -> Icon(Icons.Rounded.ErrorOutline, contentDescription = null, tint = tint)
                    else -> Icon(Icons.Rounded.CheckCircle, contentDescription = null, tint = tint)
                }
            }
            Spacer(Modifier.width(Spacing.md))
            Column(Modifier.weight(1f)) {
                Text("Spotify import", style = MaterialTheme.typography.titleSmall, color = colors.textHigh)
                Text(status.message, style = MaterialTheme.typography.bodySmall, color = colors.textMedium)
            }
            if (!status.isRunning) {
                CircleIconButton(Icons.Rounded.Close, "Dismiss import status", onClick = onDismiss, tint = colors.textLow, iconSize = 20.dp)
            }
        }
        if (status.isRunning) {
            Spacer(Modifier.height(Spacing.sm))
            GradientProgressBar(progress = null, height = 3.dp)
        }
        if (status.notFound.isNotEmpty()) {
            Spacer(Modifier.height(Spacing.sm))
            Text(
                if (showMissing) "Hide songs that weren't found" else "Show ${status.notFound.size} songs that weren't found",
                style = MaterialTheme.typography.labelLarge,
                color = colors.accentSecondary,
                modifier = Modifier
                    .clip(Shapes.pill)
                    .pressable(onClick = { showMissing = !showMissing })
                    .padding(vertical = Spacing.sm),
            )
            if (showMissing) {
                status.notFound.forEach { song ->
                    Text("• $song", style = MaterialTheme.typography.bodySmall, color = colors.textMedium, maxLines = 1, overflow = TextOverflow.Ellipsis)
                }
            }
        }
    }
}
