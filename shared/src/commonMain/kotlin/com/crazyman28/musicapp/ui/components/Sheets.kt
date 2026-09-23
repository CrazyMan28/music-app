package com.crazyman28.musicapp.ui.components

import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.navigationBarsPadding
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.rounded.Add
import androidx.compose.material.icons.rounded.Check
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.BottomSheetDefaults
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.ModalBottomSheet
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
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
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import com.crazyman28.musicapp.data.model.PlaylistSummary
import com.crazyman28.musicapp.ui.theme.MusicTheme
import com.crazyman28.musicapp.ui.theme.Shapes
import com.crazyman28.musicapp.ui.theme.Spacing
import kotlinx.coroutines.launch

data class SheetAction(
    val label: String,
    val icon: ImageVector,
    val destructive: Boolean = false,
    val onClick: () -> Unit,
)

/**
 * Long-press / overflow action sheet with an artwork header. Every action dismisses the sheet
 * (with its slide-down animation) before running.
 */
@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun ActionSheet(
    title: String,
    subtitle: String?,
    artworkUrl: String?,
    actions: List<SheetAction>,
    onDismiss: () -> Unit,
    headerArtwork: (@Composable () -> Unit)? = null,
) {
    val state = rememberModalBottomSheetState(skipPartiallyExpanded = true)
    val scope = rememberCoroutineScope()
    val colors = MusicTheme.colors
    ModalBottomSheet(
        onDismissRequest = onDismiss,
        sheetState = state,
        containerColor = colors.surface,
        shape = Shapes.sheet,
        dragHandle = { BottomSheetDefaults.DragHandle(color = colors.textLow) },
    ) {
        Column(Modifier.navigationBarsPadding().verticalScroll(rememberScrollState()).padding(bottom = Spacing.md)) {
            Row(
                Modifier.fillMaxWidth().padding(horizontal = Spacing.gutter, vertical = Spacing.sm),
                verticalAlignment = Alignment.CenterVertically,
            ) {
                if (headerArtwork != null) headerArtwork() else Artwork(url = artworkUrl, seed = title, size = 56.dp)
                Spacer(Modifier.width(Spacing.md))
                Column(Modifier.weight(1f)) {
                    Text(title, style = MaterialTheme.typography.titleMedium, color = colors.textHigh, maxLines = 2, overflow = TextOverflow.Ellipsis)
                    subtitle?.let { Text(it, style = MaterialTheme.typography.bodyMedium, color = colors.textMedium, maxLines = 1, overflow = TextOverflow.Ellipsis) }
                }
            }
            Box(Modifier.padding(vertical = Spacing.sm).fillMaxWidth().height(1.dp).background(colors.hairline))
            actions.forEach { action ->
                SheetRow(
                    label = action.label,
                    icon = action.icon,
                    destructive = action.destructive,
                    onClick = {
                        scope.launch { state.hide() }.invokeOnCompletion {
                            onDismiss()
                            action.onClick()
                        }
                    },
                )
            }
        }
    }
}

@Composable
private fun SheetRow(label: String, icon: ImageVector, destructive: Boolean, onClick: () -> Unit) {
    val colors = MusicTheme.colors
    val tint = if (destructive) colors.danger else colors.textHigh
    Row(
        Modifier
            .fillMaxWidth()
            .heightIn(min = 52.dp)
            .pressable(onClick = onClick, pressedScale = 0.99f)
            .padding(horizontal = Spacing.gutter),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Icon(icon, contentDescription = null, tint = if (destructive) colors.danger else colors.textMedium, modifier = Modifier.size(22.dp))
        Spacer(Modifier.width(Spacing.lg))
        Text(label, style = MaterialTheme.typography.bodyLarge, color = tint)
    }
}

/**
 * Pick a playlist (for "Add to playlist" / "Move to playlist"). Includes an inline "New playlist"
 * row that creates one and immediately selects it.
 */
@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun PlaylistPickerSheet(
    title: String,
    playlists: List<PlaylistSummary>,
    onPick: (PlaylistSummary) -> Unit,
    onCreateAndPick: (String) -> Unit,
    onDismiss: () -> Unit,
    excludeIds: Set<Long> = emptySet(),
    checkedIds: Set<Long> = emptySet(),
) {
    val state = rememberModalBottomSheetState(skipPartiallyExpanded = true)
    val scope = rememberCoroutineScope()
    var showCreate by remember { mutableStateOf(false) }
    val colors = MusicTheme.colors
    fun close(then: () -> Unit) {
        scope.launch { state.hide() }.invokeOnCompletion { onDismiss(); then() }
    }
    ModalBottomSheet(
        onDismissRequest = onDismiss,
        sheetState = state,
        containerColor = colors.surface,
        shape = Shapes.sheet,
        dragHandle = { BottomSheetDefaults.DragHandle(color = colors.textLow) },
    ) {
        Text(
            title,
            style = MaterialTheme.typography.titleLarge,
            color = colors.textHigh,
            modifier = Modifier.padding(horizontal = Spacing.gutter, vertical = Spacing.sm),
        )
        LazyColumn(Modifier.navigationBarsPadding().padding(bottom = Spacing.md)) {
            item {
                Row(
                    Modifier.fillMaxWidth().pressable(onClick = { showCreate = true }).padding(horizontal = Spacing.gutter, vertical = Spacing.sm),
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    GradientIconTile(Icons.Rounded.Add, colors.accentGradient, Modifier.size(52.dp), shape = Shapes.artworkSmall)
                    Spacer(Modifier.width(Spacing.md))
                    Text("New playlist", style = MaterialTheme.typography.titleMedium, color = colors.textHigh)
                }
            }
            items(playlists.filterNot { it.id in excludeIds }, key = { it.id }) { playlist ->
                val checked = playlist.id in checkedIds
                Row(
                    Modifier.fillMaxWidth().pressable(onClick = { close { onPick(playlist) } }).padding(horizontal = Spacing.gutter, vertical = Spacing.sm),
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    ArtworkMosaic(urls = playlist.artworkUrls, seed = playlist.name, modifier = Modifier.size(52.dp), shape = Shapes.artworkSmall)
                    Spacer(Modifier.width(Spacing.md))
                    Column(Modifier.weight(1f)) {
                        Text(playlist.name, style = MaterialTheme.typography.titleMedium, color = colors.textHigh, maxLines = 1, overflow = TextOverflow.Ellipsis)
                        Text(songCountLabel(playlist.songCount), style = MaterialTheme.typography.bodySmall, color = colors.textMedium)
                    }
                    if (checked) {
                        Icon(Icons.Rounded.Check, contentDescription = "Already in playlist", tint = colors.accentSecondary, modifier = Modifier.padding(end = Spacing.sm))
                    }
                }
            }
        }
    }
    if (showCreate) {
        NameDialog(
            title = "New playlist",
            confirmLabel = "Create",
            onConfirm = { name ->
                showCreate = false
                close { onCreateAndPick(name) }
            },
            onDismiss = { showCreate = false },
        )
    }
}

/** Single-field name dialog for creating / renaming playlists. Auto-focuses the field. */
@Composable
fun NameDialog(
    title: String,
    confirmLabel: String,
    onConfirm: (String) -> Unit,
    onDismiss: () -> Unit,
    initial: String = "",
) {
    var name by remember { mutableStateOf(initial) }
    val focus = remember { FocusRequester() }
    LaunchedEffect(Unit) { focus.requestFocus() }
    val colors = MusicTheme.colors
    AlertDialog(
        onDismissRequest = onDismiss,
        containerColor = colors.surface,
        shape = Shapes.card,
        title = { Text(title, style = MaterialTheme.typography.headlineSmall) },
        text = {
            AppTextField(
                value = name,
                onValueChange = { name = it },
                placeholder = "Playlist name",
                onImeAction = { if (name.isNotBlank()) onConfirm(name.trim()) },
                modifier = Modifier.focusRequester(focus),
            )
        },
        confirmButton = {
            TextButton(onClick = { onConfirm(name.trim()) }, enabled = name.isNotBlank()) {
                Text(confirmLabel, color = if (name.isNotBlank()) colors.accentSecondary else colors.textLow)
            }
        },
        dismissButton = { TextButton(onClick = onDismiss) { Text("Cancel", color = colors.textMedium) } },
    )
}

/** Destructive confirmation. */
@Composable
fun ConfirmDialog(
    title: String,
    message: String,
    confirmLabel: String,
    onConfirm: () -> Unit,
    onDismiss: () -> Unit,
) {
    val colors = MusicTheme.colors
    AlertDialog(
        onDismissRequest = onDismiss,
        containerColor = colors.surface,
        shape = Shapes.card,
        title = { Text(title, style = MaterialTheme.typography.headlineSmall) },
        text = { Text(message, style = MaterialTheme.typography.bodyMedium, color = colors.textMedium) },
        confirmButton = { TextButton(onClick = onConfirm) { Text(confirmLabel, color = colors.danger) } },
        dismissButton = { TextButton(onClick = onDismiss) { Text("Cancel", color = colors.textMedium) } },
    )
}

fun songCountLabel(count: Int): String = if (count == 1) "1 song" else "$count songs"

@Composable
internal fun HairlineDivider(modifier: Modifier = Modifier) {
    Box(modifier.fillMaxWidth().height(1.dp).clip(Shapes.pill).background(MusicTheme.colors.hairline))
}
