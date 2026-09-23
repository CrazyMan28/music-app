package com.crazyman28.musicapp.ui.components

import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.rounded.ErrorOutline
import androidx.compose.material.icons.rounded.Refresh
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.dp
import com.crazyman28.musicapp.ui.theme.MusicTheme
import com.crazyman28.musicapp.ui.theme.Shapes
import com.crazyman28.musicapp.ui.theme.Sizes
import com.crazyman28.musicapp.ui.theme.Spacing

/**
 * Intentional empty state: glowing icon medallion, a headline, one line of guidance, and an
 * optional primary action.
 */
@Composable
fun EmptyState(
    icon: ImageVector,
    title: String,
    message: String,
    modifier: Modifier = Modifier,
    actionLabel: String? = null,
    actionIcon: ImageVector? = null,
    onAction: (() -> Unit)? = null,
    compact: Boolean = false,
    secondaryActions: (@Composable () -> Unit)? = null,
) {
    val colors = MusicTheme.colors
    Column(
        modifier = modifier
            .fillMaxWidth()
            .padding(horizontal = Spacing.xxl, vertical = if (compact) Spacing.xl else Spacing.huge),
        horizontalAlignment = Alignment.CenterHorizontally,
    ) {
        Box(
            modifier = Modifier
                .size(if (compact) 64.dp else 88.dp)
                .accentGlow(colors.accentGlow, radiusFraction = 0.7f, centerFraction = androidx.compose.ui.geometry.Offset(0.5f, 0.5f)),
            contentAlignment = Alignment.Center,
        ) {
            Box(
                modifier = Modifier
                    .size(if (compact) 52.dp else 68.dp)
                    .clip(Shapes.pill)
                    .background(Brush.linearGradient(listOf(colors.accentSoft, colors.surfaceRaised))),
                contentAlignment = Alignment.Center,
            ) {
                Icon(icon, contentDescription = null, tint = colors.accentSecondary, modifier = Modifier.size(if (compact) 24.dp else 30.dp))
            }
        }
        Spacer(Modifier.height(Spacing.lg))
        Text(title, style = MaterialTheme.typography.titleLarge, color = colors.textHigh, textAlign = TextAlign.Center)
        Spacer(Modifier.height(Spacing.xs))
        Text(message, style = MaterialTheme.typography.bodyMedium, color = colors.textMedium, textAlign = TextAlign.Center)
        if (actionLabel != null && onAction != null) {
            Spacer(Modifier.height(Spacing.xl))
            GradientButton(text = actionLabel, onClick = onAction, icon = actionIcon)
        }
        if (secondaryActions != null) {
            Spacer(Modifier.height(Spacing.md))
            Row(horizontalArrangement = Arrangement.spacedBy(Spacing.sm, Alignment.CenterHorizontally)) { secondaryActions() }
        }
    }
}

/** Error state with retry. [offline] swaps the wording for connectivity failures. */
@Composable
fun ErrorState(
    message: String,
    modifier: Modifier = Modifier,
    title: String = "Something went wrong",
    icon: ImageVector = Icons.Rounded.ErrorOutline,
    onRetry: (() -> Unit)? = null,
) {
    val colors = MusicTheme.colors
    Column(
        modifier = modifier.fillMaxWidth().padding(horizontal = Spacing.xxl, vertical = Spacing.xxxl),
        horizontalAlignment = Alignment.CenterHorizontally,
    ) {
        Box(
            Modifier.size(60.dp).clip(Shapes.pill).background(colors.danger.copy(alpha = 0.12f)),
            contentAlignment = Alignment.Center,
        ) {
            Icon(icon, contentDescription = null, tint = colors.danger, modifier = Modifier.size(28.dp))
        }
        Spacer(Modifier.height(Spacing.lg))
        Text(title, style = MaterialTheme.typography.titleMedium, color = colors.textHigh, textAlign = TextAlign.Center)
        Spacer(Modifier.height(Spacing.xs))
        Text(message, style = MaterialTheme.typography.bodyMedium, color = colors.textMedium, textAlign = TextAlign.Center, maxLines = 5)
        if (onRetry != null) {
            Spacer(Modifier.height(Spacing.lg))
            TonalButton(text = "Try again", onClick = onRetry, icon = Icons.Rounded.Refresh)
        }
    }
}

/** Small inline banner (info / security / warning). Not a giant block - one icon, one or two lines. */
@Composable
fun InfoBanner(
    text: String,
    icon: ImageVector,
    modifier: Modifier = Modifier,
    tint: Color = MusicTheme.colors.accentSecondary,
    title: String? = null,
    trailing: @Composable (() -> Unit)? = null,
) {
    Row(
        modifier = modifier
            .fillMaxWidth()
            .clip(Shapes.input)
            .background(tint.copy(alpha = 0.09f))
            .padding(horizontal = Spacing.md, vertical = Spacing.md),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Icon(icon, contentDescription = null, tint = tint, modifier = Modifier.size(Sizes.iconSmall))
        Spacer(Modifier.width(Spacing.md))
        Column(Modifier.weight(1f)) {
            title?.let { Text(it, style = MaterialTheme.typography.labelLarge, color = MusicTheme.colors.textHigh) }
            Text(text, style = MaterialTheme.typography.bodySmall, color = MusicTheme.colors.textMedium)
        }
        trailing?.let {
            Spacer(Modifier.width(Spacing.sm))
            it()
        }
    }
}

/** Skeleton row matching [SongRow]'s geometry. */
@Composable
fun SongRowSkeleton(modifier: Modifier = Modifier) {
    Row(
        modifier = modifier.fillMaxWidth().padding(horizontal = Spacing.gutter, vertical = Spacing.sm),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Box(Modifier.size(Sizes.rowArtwork).shimmer(Shapes.artworkSmall))
        Spacer(Modifier.width(Spacing.md))
        Column(Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(Spacing.sm)) {
            Box(Modifier.fillMaxWidth(0.7f).height(14.dp).shimmer(RoundedCornerShape(4.dp)))
            Box(Modifier.fillMaxWidth(0.4f).height(12.dp).shimmer(RoundedCornerShape(4.dp)))
        }
    }
}

@Composable
fun SkeletonList(count: Int, modifier: Modifier = Modifier) {
    Column(modifier) { repeat(count) { SongRowSkeleton() } }
}
