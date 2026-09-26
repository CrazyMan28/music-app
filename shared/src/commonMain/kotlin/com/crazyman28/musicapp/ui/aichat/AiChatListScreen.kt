package com.crazyman28.musicapp.ui.aichat

import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.rounded.ArrowForward
import androidx.compose.material.icons.automirrored.rounded.Chat
import androidx.compose.material.icons.rounded.Add
import androidx.compose.material.icons.rounded.AutoAwesome
import androidx.compose.material.icons.rounded.Delete
import androidx.compose.material.icons.rounded.Edit
import androidx.compose.material.icons.rounded.MoreVert
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import com.crazyman28.musicapp.data.db.ChatSessionEntity
import com.crazyman28.musicapp.ui.components.ActionSheet
import com.crazyman28.musicapp.ui.components.CircleIconButton
import com.crazyman28.musicapp.ui.components.EmptyState
import com.crazyman28.musicapp.ui.components.LargeHeader
import com.crazyman28.musicapp.ui.components.NameDialog
import com.crazyman28.musicapp.ui.components.SectionHeader
import com.crazyman28.musicapp.ui.components.SheetAction
import com.crazyman28.musicapp.ui.components.SuggestionPill
import com.crazyman28.musicapp.ui.components.pressable
import com.crazyman28.musicapp.ui.shell.LocalAppNavigator
import com.crazyman28.musicapp.ui.shell.LocalBottomChromePadding
import com.crazyman28.musicapp.ui.theme.MusicTheme
import com.crazyman28.musicapp.ui.theme.Shapes
import com.crazyman28.musicapp.ui.theme.Spacing
import org.koin.compose.viewmodel.koinViewModel
import java.text.DateFormat
import java.util.Date

@Composable
fun AiChatListScreen(
    modifier: Modifier = Modifier,
    viewModel: AiChatListViewModel = koinViewModel(),
) {
    val navigator = LocalAppNavigator.current
    val sessions by viewModel.sessions.collectAsStateWithLifecycle()
    val bottomPadding = LocalBottomChromePadding.current
    val colors = MusicTheme.colors

    var menuFor by remember { mutableStateOf<ChatSessionEntity?>(null) }
    var renameFor by remember { mutableStateOf<ChatSessionEntity?>(null) }

    LazyColumn(
        modifier = modifier.fillMaxSize(),
        contentPadding = PaddingValues(bottom = bottomPadding + Spacing.xl),
    ) {
        item(key = "header") {
            LargeHeader(
                title = "Chats",
                subtitle = if (sessions.isEmpty()) "Talk to AI about your library" else "${sessions.size} saved locally",
            ) {
                CircleIconButton(
                    Icons.Rounded.Add,
                    "New chat",
                    onClick = { viewModel.createChat { id -> navigator.openAiChat(id) } },
                    filled = true,
                    container = colors.accentSoft,
                    tint = colors.accentSecondary,
                )
            }
        }

        item(key = "shortcuts") {
            Row(
                Modifier
                    .fillMaxWidth()
                    .padding(horizontal = Spacing.gutter, vertical = Spacing.sm),
                horizontalArrangement = Arrangement.spacedBy(Spacing.sm),
            ) {
                SuggestionPill(
                    label = "Discover songs",
                    icon = Icons.Rounded.AutoAwesome,
                    onClick = { navigator.openAiDiscover() },
                )
            }
        }

        if (sessions.isEmpty()) {
            item(key = "empty") {
                EmptyState(
                    icon = Icons.AutoMirrored.Rounded.Chat,
                    title = "No chats yet",
                    message = "Ask AI to organize playlists, label songs, search your library, or just talk music. Chats stay on this device.",
                    actionLabel = "New chat",
                    actionIcon = Icons.Rounded.Add,
                    onAction = { viewModel.createChat { id -> navigator.openAiChat(id) } },
                )
            }
        } else {
            item(key = "list-header") {
                SectionHeader(title = "Recent")
            }
            items(sessions, key = { it.id }) { session ->
                ChatSessionRow(
                    session = session,
                    onClick = { navigator.openAiChat(session.id) },
                    onMore = { menuFor = session },
                )
            }
        }
    }

    menuFor?.let { session ->
        ActionSheet(
            title = session.title,
            subtitle = formatChatTime(session.updatedAt),
            artworkUrl = null,
            actions = listOf(
                SheetAction("Rename", Icons.Rounded.Edit) { renameFor = session },
                SheetAction("Delete", Icons.Rounded.Delete) { viewModel.deleteChat(session.id) },
            ),
            onDismiss = { menuFor = null },
        )
    }
    renameFor?.let { session ->
        NameDialog(
            title = "Rename chat",
            confirmLabel = "Save",
            initial = session.title,
            onConfirm = { name ->
                viewModel.renameChat(session.id, name)
                renameFor = null
            },
            onDismiss = { renameFor = null },
        )
    }
}

@Composable
private fun ChatSessionRow(
    session: ChatSessionEntity,
    onClick: () -> Unit,
    onMore: () -> Unit,
) {
    val colors = MusicTheme.colors
    Row(
        Modifier
            .fillMaxWidth()
            .heightIn(min = 64.dp)
            .pressable(onClick = onClick, pressedScale = 0.99f)
            .padding(start = Spacing.gutter, end = Spacing.xs, top = Spacing.sm, bottom = Spacing.sm),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Box(
            Modifier
                .size(48.dp)
                .clip(Shapes.artworkSmall)
                .background(colors.accentSoft),
            contentAlignment = Alignment.Center,
        ) {
            Icon(Icons.AutoMirrored.Rounded.Chat, contentDescription = null, tint = colors.accentSecondary, modifier = Modifier.size(22.dp))
        }
        Spacer(Modifier.width(Spacing.md))
        Column(Modifier.weight(1f)) {
            Text(
                session.title,
                style = MaterialTheme.typography.titleMedium,
                color = colors.textHigh,
                maxLines = 1,
                overflow = TextOverflow.Ellipsis,
            )
            Spacer(Modifier.height(Spacing.xxs))
            Text(
                formatChatTime(session.updatedAt),
                style = MaterialTheme.typography.bodySmall,
                color = colors.textMedium,
                maxLines = 1,
            )
        }
        CircleIconButton(Icons.Rounded.MoreVert, "Chat options", onClick = onMore, tint = colors.textLow, iconSize = 18.dp)
        Icon(Icons.AutoMirrored.Rounded.ArrowForward, contentDescription = null, tint = colors.textLow, modifier = Modifier.size(18.dp).padding(end = Spacing.sm))
    }
}

private fun formatChatTime(epochMs: Long): String =
    DateFormat.getDateTimeInstance(DateFormat.MEDIUM, DateFormat.SHORT).format(Date(epochMs))
