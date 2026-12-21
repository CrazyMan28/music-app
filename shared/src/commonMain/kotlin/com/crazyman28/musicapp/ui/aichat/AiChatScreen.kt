package com.crazyman28.musicapp.ui.aichat

import androidx.compose.animation.AnimatedContent
import androidx.compose.animation.animateColorAsState
import androidx.compose.animation.core.LinearEasing
import androidx.compose.animation.core.RepeatMode
import androidx.compose.animation.core.animateFloat
import androidx.compose.animation.core.infiniteRepeatable
import androidx.compose.animation.core.rememberInfiniteTransition
import androidx.compose.animation.core.tween
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.animation.togetherWith
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.interaction.MutableInteractionSource
import androidx.compose.foundation.interaction.collectIsFocusedAsState
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.imePadding
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.statusBarsPadding
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.lazy.rememberLazyListState
import androidx.compose.foundation.text.BasicTextField
import androidx.compose.foundation.text.KeyboardActions
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.rounded.ArrowBack
import androidx.compose.material.icons.rounded.ArrowUpward
import androidx.compose.material.icons.rounded.AutoAwesome
import androidx.compose.material.icons.rounded.Build
import androidx.compose.material.icons.rounded.Key
import androidx.compose.material.icons.rounded.LibraryMusic
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.remember
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.SolidColor
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.platform.LocalFocusManager
import androidx.compose.ui.platform.LocalSoftwareKeyboardController
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.heading
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.input.ImeAction
import androidx.compose.ui.text.input.KeyboardCapitalization
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import com.crazyman28.musicapp.data.ai.AiReadiness
import com.crazyman28.musicapp.data.ai.onDeviceAiSupported
import com.crazyman28.musicapp.data.mistral.AiProviderMessages
import com.crazyman28.musicapp.data.aichat.PendingLibraryConfirm
import com.crazyman28.musicapp.ui.common.PlatformBackHandler
import com.crazyman28.musicapp.ui.common.trackTextInputFocus
import com.crazyman28.musicapp.ui.components.CircleIconButton
import com.crazyman28.musicapp.ui.components.EmptyState
import com.crazyman28.musicapp.ui.components.GradientButton
import com.crazyman28.musicapp.ui.components.InfoBanner
import com.crazyman28.musicapp.ui.components.SuggestionPill
import com.crazyman28.musicapp.ui.components.TonalButton
import com.crazyman28.musicapp.ui.components.pressable
import com.crazyman28.musicapp.ui.shell.LocalAppNavigator
import com.crazyman28.musicapp.ui.shell.LocalBottomChromePadding
import com.crazyman28.musicapp.ui.theme.MusicTheme
import com.crazyman28.musicapp.ui.theme.Shapes
import com.crazyman28.musicapp.ui.theme.Spacing
import org.koin.compose.viewmodel.koinViewModel

private val StarterPrompts = listOf(
    "Organize my library by artist",
    "Show my playlists",
    "Find workout songs in my library",
    "Create a Chill playlist",
)

@Composable
fun AiChatScreen(
    onBack: () -> Unit,
    modifier: Modifier = Modifier,
    viewModel: AiChatViewModel = koinViewModel(),
) {
    val navigator = LocalAppNavigator.current
    val session by viewModel.session.collectAsStateWithLifecycle()
    val messages by viewModel.messages.collectAsStateWithLifecycle()
    val ui by viewModel.uiState.collectAsStateWithLifecycle()
    val colors = MusicTheme.colors
    val keyboard = LocalSoftwareKeyboardController.current
    val focusManager = LocalFocusManager.current
    val listState = rememberLazyListState()
    val visible = remember(messages) { viewModel.visibleMessages(messages) }
    val bottomChrome = LocalBottomChromePadding.current

    LaunchedEffect(visible.size, ui.sending) {
        val target = when {
            ui.sending -> visible.size
            visible.isNotEmpty() -> visible.lastIndex
            else -> return@LaunchedEffect
        }
        listState.animateScrollToItem(target)
    }

    fun send() {
        keyboard?.hide()
        focusManager.clearFocus()
        viewModel.send()
    }

    PlatformBackHandler(onBack = onBack)

    Column(
        modifier
            .fillMaxSize()
            .imePadding(),
    ) {
        ChatTopBar(
            title = session?.title ?: "Chat",
            onBack = onBack,
        )

        when (val readiness = ui.readiness) {
            is AiReadiness.MissingKey -> InfoBanner(
                title = "Connect ${readiness.provider.shortName}",
                text = "Library chat needs an AI provider. " + AiProviderMessages.setupHint(readiness.provider, offerOnDevice = false) +
                    if (onDeviceAiSupported()) " On-device models still work in Discover songs." else "",
                icon = Icons.Rounded.Key,
                tint = colors.warning,
                modifier = Modifier.padding(horizontal = Spacing.gutter, vertical = Spacing.sm),
                trailing = {
                    Row(horizontalArrangement = Arrangement.spacedBy(Spacing.sm)) {
                        TonalButton(
                            text = "Discover",
                            onClick = { navigator.openAiDiscover() },
                            contentPadding = PaddingValues(horizontal = Spacing.lg, vertical = Spacing.sm),
                        )
                        TonalButton(
                            text = "Settings",
                            onClick = { navigator.openSettings() },
                            contentPadding = PaddingValues(horizontal = Spacing.lg, vertical = Spacing.sm),
                        )
                    }
                },
            )
            AiReadiness.MissingModel -> Unit
            is AiReadiness.Ready -> Unit
        }

        ui.error?.let { err ->
            InfoBanner(
                text = err,
                icon = Icons.Rounded.AutoAwesome,
                tint = colors.danger,
                modifier = Modifier.padding(horizontal = Spacing.gutter, vertical = Spacing.sm),
            )
        }

        ui.pendingConfirm?.let { pending ->
            val title = when (pending) {
                is PendingLibraryConfirm.DeleteSong -> "Delete song?"
                is PendingLibraryConfirm.DeletePlaylist -> "Delete playlist?"
            }
            InfoBanner(
                title = title,
                text = pending.label,
                icon = Icons.Rounded.AutoAwesome,
                tint = colors.warning,
                modifier = Modifier.padding(horizontal = Spacing.gutter, vertical = Spacing.sm),
                trailing = {
                    Row(horizontalArrangement = Arrangement.spacedBy(Spacing.sm)) {
                        TonalButton(
                            text = "Cancel",
                            onClick = viewModel::dismissPendingConfirm,
                            contentPadding = PaddingValues(horizontal = Spacing.md, vertical = Spacing.sm),
                        )
                        GradientButton(
                            text = "Confirm",
                            onClick = viewModel::confirmPendingDelete,
                            contentPadding = PaddingValues(horizontal = Spacing.md, vertical = Spacing.sm),
                        )
                    }
                },
            )
        }

        Box(modifier = Modifier.weight(1f).fillMaxWidth()) {
            if (visible.isEmpty() && !ui.sending) {
                EmptyState(
                    icon = Icons.Rounded.LibraryMusic,
                    title = "Library chat",
                    message = "Ask me to make playlists, label songs, clean up, search online, or just talk music.",
                    compact = true,
                    secondaryActions = {
                        StarterPrompts.take(2).forEach { prompt ->
                            SuggestionPill(
                                label = prompt,
                                icon = Icons.Rounded.AutoAwesome,
                                onClick = {
                                    viewModel.onInputChanged(prompt)
                                    if (ui.readiness is AiReadiness.Ready) send()
                                },
                            )
                        }
                    },
                )
            } else {
                LazyColumn(
                    state = listState,
                    modifier = Modifier.fillMaxSize(),
                    contentPadding = PaddingValues(
                        start = Spacing.gutter,
                        end = Spacing.gutter,
                        top = Spacing.sm,
                        bottom = Spacing.lg,
                    ),
                    verticalArrangement = Arrangement.spacedBy(Spacing.md),
                ) {
                    items(visible, key = { it.id }) { msg ->
                        when (msg) {
                            is VisibleChatMessage.User -> UserBubble(msg.text)
                            is VisibleChatMessage.Assistant -> AssistantBubble(msg.text, msg.usedTools)
                            is VisibleChatMessage.ToolActivity -> ToolChip(msg.label)
                        }
                    }
                    if (ui.sending) {
                        item(key = "thinking") { ThinkingBubble() }
                    }
                }
            }
        }

        if (visible.isEmpty() && !ui.sending) {
            Row(
                Modifier
                    .fillMaxWidth()
                    .padding(horizontal = Spacing.gutter, vertical = Spacing.xs),
                horizontalArrangement = Arrangement.spacedBy(Spacing.sm),
            ) {
                StarterPrompts.drop(2).forEach { prompt ->
                    SuggestionPill(
                        label = prompt,
                        onClick = {
                            viewModel.onInputChanged(prompt)
                            if (ui.readiness is AiReadiness.Ready) send()
                        },
                    )
                }
            }
        }

        ChatComposer(
            value = ui.input,
            onValueChange = viewModel::onInputChanged,
            onSend = ::send,
            loading = ui.sending,
            enabled = ui.readiness is AiReadiness.Ready,
            modifier = Modifier.padding(bottom = bottomChrome),
        )
    }
}

@Composable
private fun ChatTopBar(title: String, onBack: () -> Unit) {
    val colors = MusicTheme.colors
    Row(
        Modifier
            .fillMaxWidth()
            .statusBarsPadding()
            .heightIn(min = 56.dp)
            .padding(horizontal = Spacing.xs),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        CircleIconButton(Icons.AutoMirrored.Rounded.ArrowBack, "Back", onClick = onBack)
        Text(
            title,
            style = MaterialTheme.typography.titleMedium,
            color = colors.textHigh,
            maxLines = 1,
            overflow = TextOverflow.Ellipsis,
            modifier = Modifier
                .weight(1f)
                .padding(horizontal = Spacing.sm)
                .semantics { heading() },
        )
    }
}

@Composable
private fun UserBubble(text: String) {
    val colors = MusicTheme.colors
    Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.End) {
        Text(
            text,
            style = MaterialTheme.typography.bodyLarge,
            color = colors.onAccent,
            modifier = Modifier
                .widthIn(max = 320.dp)
                .clip(Shapes.card)
                .background(colors.accentGradient)
                .padding(horizontal = Spacing.lg, vertical = Spacing.md),
        )
    }
}

@Composable
private fun AssistantBubble(text: String, usedTools: Boolean) {
    val colors = MusicTheme.colors
    Column(Modifier.fillMaxWidth(), horizontalAlignment = Alignment.Start) {
        if (usedTools) {
            ToolChip("Used library tools")
            Spacer(Modifier.size(Spacing.xs))
        }
        Text(
            text,
            style = MaterialTheme.typography.bodyLarge,
            color = colors.textHigh,
            modifier = Modifier
                .widthIn(max = 340.dp)
                .clip(Shapes.card)
                .background(colors.surfaceRaised)
                .padding(horizontal = Spacing.lg, vertical = Spacing.md),
        )
    }
}

@Composable
private fun ToolChip(label: String) {
    val colors = MusicTheme.colors
    Row(
        Modifier
            .clip(Shapes.pill)
            .background(colors.accentSoft)
            .padding(horizontal = Spacing.md, vertical = Spacing.xs),
        verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.spacedBy(Spacing.xs),
    ) {
        Icon(Icons.Rounded.Build, contentDescription = null, tint = colors.accentSecondary, modifier = Modifier.size(14.dp))
        Text(label, style = MaterialTheme.typography.labelMedium, color = colors.accentSecondary, maxLines = 1, overflow = TextOverflow.Ellipsis)
    }
}

@Composable
private fun ThinkingBubble() {
    val colors = MusicTheme.colors
    val spin = rememberInfiniteTransition(label = "think")
    val angle by spin.animateFloat(0f, 360f, infiniteRepeatable(tween(900, easing = LinearEasing), RepeatMode.Restart), label = "a")
    Row(
        Modifier
            .clip(Shapes.card)
            .background(colors.surfaceRaised)
            .padding(horizontal = Spacing.lg, vertical = Spacing.md),
        verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.spacedBy(Spacing.sm),
    ) {
        Icon(
            Icons.Rounded.AutoAwesome,
            contentDescription = null,
            tint = colors.accentSecondary,
            modifier = Modifier.size(18.dp).graphicsLayer { rotationZ = angle },
        )
        Text("Working…", style = MaterialTheme.typography.bodyMedium, color = colors.textMedium)
    }
}

/** Matches AskScreen's PromptComposer: raised card, accent focus ring, round send. */
@Composable
private fun ChatComposer(
    value: String,
    onValueChange: (String) -> Unit,
    onSend: () -> Unit,
    loading: Boolean,
    enabled: Boolean,
    modifier: Modifier = Modifier,
) {
    val colors = MusicTheme.colors
    val interaction = remember { MutableInteractionSource() }
    val focused by interaction.collectIsFocusedAsState()
    val ring by animateColorAsState(if (focused) colors.accent else colors.hairline, label = "composerRing")
    val canSend = enabled && !loading && value.isNotBlank()
    Box(
        modifier
            .padding(horizontal = Spacing.gutter, vertical = Spacing.sm)
            .fillMaxWidth()
            .clip(Shapes.card)
            .background(colors.surfaceRaised)
            .border(
                width = if (focused) 1.5.dp else 1.dp,
                brush = if (focused) Brush.linearGradient(listOf(colors.accent, colors.accentSecondary)) else SolidColor(ring),
                shape = Shapes.card,
            )
            .padding(start = Spacing.lg, end = Spacing.sm, top = Spacing.md, bottom = Spacing.sm),
    ) {
        Column {
            BasicTextField(
                value = value,
                onValueChange = { if (it.length <= AiChatViewModel.MAX_INPUT) onValueChange(it) },
                enabled = enabled,
                interactionSource = interaction,
                textStyle = MaterialTheme.typography.bodyLarge.copy(color = colors.textHigh),
                cursorBrush = SolidColor(colors.accent),
                keyboardOptions = KeyboardOptions(imeAction = ImeAction.Send, capitalization = KeyboardCapitalization.Sentences),
                keyboardActions = KeyboardActions(onSend = { if (canSend) onSend() }),
                maxLines = 5,
                modifier = Modifier.fillMaxWidth().heightIn(min = 48.dp).padding(end = Spacing.sm).trackTextInputFocus(),
                decorationBox = { inner ->
                    Box {
                        if (value.isEmpty()) {
                            Text(
                                "Ask about your library…",
                                style = MaterialTheme.typography.bodyLarge,
                                color = colors.textLow,
                            )
                        }
                        inner()
                    }
                },
            )
            Row(Modifier.fillMaxWidth(), verticalAlignment = Alignment.CenterVertically) {
                Text(
                    if (value.isNotEmpty()) "${value.length}/${AiChatViewModel.MAX_INPUT}" else "",
                    style = MaterialTheme.typography.labelSmall,
                    color = colors.textLow,
                    modifier = Modifier.weight(1f),
                )
                Box(
                    Modifier
                        .size(44.dp)
                        .clip(Shapes.pill)
                        .background(if (enabled || loading) colors.accentGradient else SolidColor(colors.surfaceHighest))
                        .pressable(onClick = onSend, enabled = canSend, pressedScale = 0.88f, role = Role.Button)
                        .semantics { contentDescription = "Send message" },
                    contentAlignment = Alignment.Center,
                ) {
                    AnimatedContent(loading, transitionSpec = { fadeIn() togetherWith fadeOut() }, label = "send") { isLoading ->
                        if (isLoading) {
                            val spin = rememberInfiniteTransition(label = "sendSpin")
                            val angle by spin.animateFloat(0f, 360f, infiniteRepeatable(tween(900, easing = LinearEasing)), label = "a")
                            Icon(Icons.Rounded.AutoAwesome, contentDescription = null, tint = colors.onAccent, modifier = Modifier.size(20.dp).graphicsLayer { rotationZ = angle })
                        } else {
                            Icon(Icons.Rounded.ArrowUpward, contentDescription = null, tint = if (canSend) colors.onAccent else colors.textLow)
                        }
                    }
                }
            }
        }
    }
}
