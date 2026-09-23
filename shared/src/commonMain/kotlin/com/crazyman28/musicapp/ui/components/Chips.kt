package com.crazyman28.musicapp.ui.components

import androidx.compose.animation.animateColorAsState
import androidx.compose.animation.core.tween
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.defaultMinSize
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.selected
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import com.crazyman28.musicapp.ui.theme.MusicTheme
import com.crazyman28.musicapp.ui.theme.Shapes
import com.crazyman28.musicapp.ui.theme.Spacing

/** Selectable filter/sort pill. Selected state fills with the accent; unselected is a quiet tonal pill. */
@Composable
fun PillChip(
    label: String,
    selected: Boolean,
    onClick: () -> Unit,
    modifier: Modifier = Modifier,
    icon: ImageVector? = null,
) {
    val colors = MusicTheme.colors
    val container by animateColorAsState(if (selected) colors.accent else colors.surfaceRaised, tween(200), label = "chipBg")
    val content by animateColorAsState(if (selected) colors.onAccent else colors.textMedium, tween(200), label = "chipFg")
    Row(
        modifier = modifier
            .defaultMinSize(minHeight = 36.dp)
            .clip(Shapes.pill)
            .background(container)
            .pressable(onClick = onClick, role = Role.Tab, pressedScale = 0.94f)
            .semantics { this.selected = selected }
            .padding(horizontal = Spacing.lg, vertical = Spacing.sm),
        verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.spacedBy(6.dp),
    ) {
        icon?.let { Icon(it, contentDescription = null, tint = content, modifier = Modifier.size(16.dp)) }
        Text(label, style = MaterialTheme.typography.labelLarge, color = content, maxLines = 1)
    }
}

/** Suggestion chip: outlined with a hairline, optional leading icon. Used for prompts and recents. */
@Composable
fun SuggestionPill(
    label: String,
    onClick: () -> Unit,
    modifier: Modifier = Modifier,
    icon: ImageVector? = null,
    maxWidthLines: Int = 1,
) {
    val colors = MusicTheme.colors
    Row(
        modifier = modifier
            .defaultMinSize(minHeight = 40.dp)
            .clip(Shapes.pill)
            .background(colors.surface)
            .border(1.dp, colors.hairline, Shapes.pill)
            .pressable(onClick = onClick, pressedScale = 0.95f)
            .padding(horizontal = 14.dp, vertical = Spacing.sm),
        verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.spacedBy(Spacing.sm),
    ) {
        icon?.let { Icon(it, contentDescription = null, tint = colors.accentSecondary, modifier = Modifier.size(16.dp)) }
        Text(
            label,
            style = MaterialTheme.typography.bodyMedium,
            color = colors.textHigh,
            maxLines = maxWidthLines,
            overflow = TextOverflow.Ellipsis,
        )
    }
}

/** Tiny status badge ("Downloaded", "Failed", "In library"). */
@Composable
fun StatusBadge(
    text: String,
    color: androidx.compose.ui.graphics.Color,
    modifier: Modifier = Modifier,
    icon: ImageVector? = null,
) {
    Row(
        modifier = modifier
            .clip(Shapes.pill)
            .background(color.copy(alpha = 0.14f))
            .padding(horizontal = Spacing.sm, vertical = 3.dp),
        verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.spacedBy(Spacing.xs),
    ) {
        icon?.let { Icon(it, contentDescription = null, tint = color, modifier = Modifier.size(12.dp)) }
        Text(text, style = MaterialTheme.typography.labelSmall, color = color, maxLines = 1, overflow = TextOverflow.Ellipsis)
    }
}
