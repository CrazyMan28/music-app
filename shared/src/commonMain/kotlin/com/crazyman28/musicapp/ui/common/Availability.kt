package com.crazyman28.musicapp.ui.common

import androidx.compose.animation.AnimatedContent
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.animation.scaleIn
import androidx.compose.animation.scaleOut
import androidx.compose.animation.togetherWith
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.size
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.rounded.Close
import androidx.compose.material.icons.rounded.Download
import androidx.compose.material.icons.rounded.PlayArrow
import androidx.compose.material.icons.rounded.Refresh
import androidx.compose.material3.Icon
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.unit.dp
import com.crazyman28.musicapp.data.db.SongEntity
import com.crazyman28.musicapp.data.model.DownloadItem
import com.crazyman28.musicapp.data.model.DownloadState
import com.crazyman28.musicapp.ui.components.CircleIconButton
import com.crazyman28.musicapp.ui.components.ProgressRing
import com.crazyman28.musicapp.ui.components.pressable
import com.crazyman28.musicapp.ui.theme.MusicTheme
import com.crazyman28.musicapp.ui.theme.Sizes

/** Where a remote song (search result / AI pick) stands relative to the local library. */
sealed interface Availability {
    data object Remote : Availability
    data class Downloading(val item: DownloadItem) : Availability
    data class Failed(val item: DownloadItem) : Availability
    data class InLibrary(val song: SongEntity) : Availability
}

/** Resolves availability for [videoId] against the library and the live download list. */
fun availabilityOf(videoId: String?, songsByVideo: Map<String, SongEntity>, downloadsByVideo: Map<String, DownloadItem>): Availability {
    if (videoId == null) return Availability.Remote
    songsByVideo[videoId]?.let { return Availability.InLibrary(it) }
    val dl = downloadsByVideo[videoId] ?: return Availability.Remote
    return when {
        dl.isActive -> Availability.Downloading(dl)
        dl.state == DownloadState.FAILED -> Availability.Failed(dl)
        else -> Availability.Remote
    }
}

/**
 * One button that morphs through a song's lifecycle: download -> progress ring (tap to cancel)
 * -> play. Failed downloads show retry.
 */
@Composable
fun DownloadActionButton(
    availability: Availability,
    title: String,
    onDownload: () -> Unit,
    onPlay: (SongEntity) -> Unit,
    onCancel: (DownloadItem) -> Unit,
    modifier: Modifier = Modifier,
    enabled: Boolean = true,
    onRetry: ((DownloadItem) -> Unit)? = null,
) {
    val colors = MusicTheme.colors
    AnimatedContent(
        targetState = availability,
        contentKey = { it::class },
        transitionSpec = { (fadeIn() + scaleIn(initialScale = 0.7f)) togetherWith (fadeOut() + scaleOut(targetScale = 0.7f)) },
        label = "downloadAction",
        modifier = modifier,
    ) { state ->
        when (state) {
            Availability.Remote -> CircleIconButton(
                icon = Icons.Rounded.Download,
                contentDescription = "Download $title",
                onClick = onDownload,
                filled = true,
                container = colors.accentSoft,
                tint = colors.accentSecondary,
                size = 44.dp,
                iconSize = 22.dp,
                enabled = enabled,
            )
            is Availability.Downloading -> Box(
                Modifier
                    .size(Sizes.minTouch)
                    .pressable(onClick = { onCancel(state.item) }, pressedScale = 0.9f, showRipple = false)
                    .semantics { contentDescription = "Downloading $title. Tap to cancel." },
                contentAlignment = Alignment.Center,
            ) {
                ProgressRing(progress = state.item.progress, size = 36.dp) {
                    Icon(Icons.Rounded.Close, contentDescription = null, tint = colors.textMedium, modifier = Modifier.size(16.dp))
                }
            }
            is Availability.Failed -> CircleIconButton(
                icon = Icons.Rounded.Refresh,
                contentDescription = "Retry download of $title",
                // Prefer onRetry so callers can cancelUniqueWork + REPLACE; falling back to
                // onDownload still works now that startDownload uses REPLACE by default.
                onClick = { onRetry?.invoke(state.item) ?: onDownload() },
                filled = true,
                container = colors.danger.copy(alpha = 0.15f),
                tint = colors.danger,
                size = 44.dp,
                iconSize = 22.dp,
            )
            is Availability.InLibrary -> CircleIconButton(
                icon = Icons.Rounded.PlayArrow,
                contentDescription = "Play $title",
                onClick = { onPlay(state.song) },
                filled = true,
                container = colors.accent,
                tint = colors.onAccent,
                size = 44.dp,
                iconSize = 24.dp,
            )
        }
    }
}
