package com.crazyman28.musicapp.ui.ask

import androidx.compose.animation.AnimatedContent
import androidx.compose.animation.AnimatedVisibility
import androidx.compose.animation.animateContentSize
import androidx.compose.animation.animateColorAsState
import androidx.compose.animation.core.LinearEasing
import androidx.compose.animation.core.RepeatMode
import androidx.compose.animation.core.animateFloat
import androidx.compose.animation.core.infiniteRepeatable
import androidx.compose.animation.core.rememberInfiniteTransition
import androidx.compose.animation.core.tween
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.animation.slideInVertically
import androidx.compose.animation.slideOutVertically
import androidx.compose.animation.togetherWith
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.FlowRow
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
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.statusBarsPadding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.itemsIndexed
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.BasicTextField
import androidx.compose.foundation.text.KeyboardActions
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.rounded.ArrowBack
import androidx.compose.material.icons.automirrored.rounded.ArrowForward
import androidx.compose.material.icons.automirrored.rounded.PlaylistAdd
import androidx.compose.material.icons.rounded.ArrowUpward
import androidx.compose.material.icons.rounded.AutoAwesome
import androidx.compose.material.icons.rounded.Compare
import androidx.compose.material.icons.rounded.Download
import androidx.compose.material.icons.rounded.History
import androidx.compose.material.icons.rounded.Key
import androidx.compose.material.icons.rounded.Memory
import androidx.compose.material.icons.rounded.Cloud
import androidx.compose.material.icons.rounded.Close
import androidx.compose.material.icons.rounded.Refresh
import androidx.compose.material.icons.rounded.Search
import androidx.compose.material.icons.rounded.TravelExplore
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.SolidColor
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.platform.LocalFocusManager
import androidx.compose.ui.platform.LocalSoftwareKeyboardController
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.heading
import androidx.compose.ui.semantics.liveRegion
import androidx.compose.ui.semantics.LiveRegionMode
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.font.FontStyle
import androidx.compose.ui.text.input.ImeAction
import androidx.compose.ui.text.input.KeyboardCapitalization
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import org.koin.compose.viewmodel.koinViewModel
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import com.crazyman28.musicapp.data.ai.AiReadiness
import com.crazyman28.musicapp.data.ai.onDeviceAiSupported
import com.crazyman28.musicapp.data.mistral.AiProviderMessages
import com.crazyman28.musicapp.data.model.SongRecommendation
import com.crazyman28.musicapp.data.settings.AiEngine
import com.crazyman28.musicapp.ui.common.Availability
import com.crazyman28.musicapp.ui.common.DownloadActionButton
import com.crazyman28.musicapp.ui.common.LocalNotificationPermission
import com.crazyman28.musicapp.ui.common.availabilityOf
import com.crazyman28.musicapp.ui.common.trackTextInputFocus
import com.crazyman28.musicapp.ui.components.ActionSheet
import com.crazyman28.musicapp.ui.components.Artwork
import com.crazyman28.musicapp.ui.components.CircleIconButton
import com.crazyman28.musicapp.ui.components.ErrorState
import com.crazyman28.musicapp.ui.components.GradientButton
import com.crazyman28.musicapp.ui.components.InfoBanner
import com.crazyman28.musicapp.ui.components.NameDialog
import com.crazyman28.musicapp.ui.components.PillChip
import com.crazyman28.musicapp.ui.components.PlaylistPickerSheet
import com.crazyman28.musicapp.ui.components.SectionHeader
import com.crazyman28.musicapp.ui.components.SheetAction
import com.crazyman28.musicapp.ui.components.SuggestionPill
import com.crazyman28.musicapp.ui.components.TonalButton
import com.crazyman28.musicapp.ui.components.accentGlow
import com.crazyman28.musicapp.ui.components.pressable
import com.crazyman28.musicapp.ui.components.shimmer
import com.crazyman28.musicapp.ui.shell.LocalAppNavigator
import com.crazyman28.musicapp.ui.shell.LocalBottomChromePadding
import com.crazyman28.musicapp.ui.shell.LocalSnackbarHost
import com.crazyman28.musicapp.ui.theme.EyebrowStyle
import com.crazyman28.musicapp.ui.theme.MusicTheme
import com.crazyman28.musicapp.ui.theme.Shapes
import com.crazyman28.musicapp.ui.theme.Spacing
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch

private val DiscoverPrompts = listOf(
    "Aggressive phonk for a car edit",
    "Sad songs like Someone Like You",
    "Popular songs from 2025",
    "Something energetic for the gym",
    "Late-night lo-fi to study to",
    "90s hip-hop classics",
    "Songs that feel like summer",
    "Dark cinematic trap",
)

private val IdentifyPrompts = listOf(
    "That 80s song with the saxophone solo",
    "Song that goes 'I'm blue da ba dee'",
    "The TikTok song with the whistling",
)

private const val MAX_PROMPT = 300

private val ThinkingLines = listOf("Reading the vibe…", "Digging through crates…", "Matching tempo & mood…", "Finding real tracks…")

@OptIn(ExperimentalLayoutApi::class)
@Composable
fun AskScreen(
    onCandidatesReady: () -> Unit,
    onBack: (() -> Unit)? = null,
    modifier: Modifier = Modifier,
    viewModel: AskViewModel = koinViewModel(),
) {
    val navigator = LocalAppNavigator.current
    val snackbar = LocalSnackbarHost.current
    val uiState by viewModel.uiState.collectAsStateWithLifecycle()
    val matches by viewModel.matches.collectAsStateWithLifecycle()
    val recents by viewModel.recentPrompts.collectAsStateWithLifecycle()
    val songsByVideo by viewModel.songsByVideo.collectAsStateWithLifecycle()
    val downloadsByVideo by viewModel.downloadsByVideo.collectAsStateWithLifecycle()
    val playlists by viewModel.playlists.collectAsStateWithLifecycle()
    val keyboard = LocalSoftwareKeyboardController.current
    val focusManager = LocalFocusManager.current
    val colors = MusicTheme.colors
    val scope = rememberCoroutineScope()
    val notifications = LocalNotificationPermission.current

    var menuFor by remember { mutableStateOf<SongRecommendation?>(null) }
    var playlistFor by remember { mutableStateOf<SongRecommendation?>(null) }
    var showSaveAll by remember { mutableStateOf(false) }

    LaunchedEffect(Unit) { viewModel.refreshKeyState() }
    if (onBack != null) {
        com.crazyman28.musicapp.ui.common.PlatformBackHandler(onBack = onBack)
    }

    fun send() {
        keyboard?.hide()
        focusManager.clearFocus()
        viewModel.submitCurrent(onCandidatesReady)
    }

    val recs = uiState.recommendations
    val showIdle = recs == null && !uiState.isLoading && uiState.errorMessage == null

    LazyColumn(
        modifier = modifier.fillMaxSize(),
        contentPadding = PaddingValues(bottom = LocalBottomChromePadding.current + Spacing.xl),
    ) {
        item(key = "hero") {
            // Full hero while idle; a compact header once there's something to look at.
            AiHero(
                compact = uiState.isLoading || recs != null,
                engineLabel = (uiState.readiness as? AiReadiness.Ready)?.let { r -> if (r.engine == AiEngine.ON_DEVICE) r.modelName ?: "On-device" else r.provider?.shortName ?: "Cloud AI" },
                onDevice = uiState.onDevice,
                onEngineClick = { if (uiState.onDevice) navigator.openModels() else navigator.openSettings() },
                onBack = onBack,
            )
        }
        when (val readiness = uiState.readiness) {
            is AiReadiness.MissingKey -> item(key = "key") {
                InfoBanner(
                    title = "Connect an AI provider",
                    text = AiProviderMessages.setupHint(readiness.provider, offerOnDevice = onDeviceAiSupported()),
                    icon = Icons.Rounded.Key,
                    tint = colors.warning,
                    modifier = Modifier.padding(horizontal = Spacing.gutter, vertical = Spacing.sm),
                    trailing = { TonalButton(text = "Set up", onClick = { navigator.openSettings() }, contentPadding = PaddingValues(horizontal = Spacing.lg, vertical = Spacing.sm)) },
                )
            }
            AiReadiness.MissingModel -> item(key = "model") {
                InfoBanner(
                    title = "Get an on-device model",
                    text = "On-device AI is on. Download a model once and ask for music with no API key.",
                    icon = Icons.Rounded.Memory,
                    tint = colors.warning,
                    modifier = Modifier.padding(horizontal = Spacing.gutter, vertical = Spacing.sm),
                    trailing = { TonalButton(text = "Models", onClick = { navigator.openModels() }, contentPadding = PaddingValues(horizontal = Spacing.lg, vertical = Spacing.sm)) },
                )
            }
            is AiReadiness.Ready -> Unit
        }
        item(key = "modes") {
            Row(Modifier.padding(horizontal = Spacing.gutter, vertical = Spacing.sm), horizontalArrangement = Arrangement.spacedBy(Spacing.sm)) {
                PillChip("Discover", selected = uiState.mode == AskMode.DISCOVER, onClick = { viewModel.setMode(AskMode.DISCOVER) }, icon = Icons.Rounded.AutoAwesome)
                PillChip("Name that song", selected = uiState.mode == AskMode.IDENTIFY, onClick = { viewModel.setMode(AskMode.IDENTIFY) }, icon = Icons.Rounded.TravelExplore)
            }
        }
        item(key = "composer") {
            PromptComposer(
                value = uiState.inputText,
                onValueChange = viewModel::onInputChanged,
                onSend = ::send,
                loading = uiState.isLoading,
                enabled = uiState.canAsk,
                placeholder = if (uiState.mode == AskMode.DISCOVER) "Describe a vibe, mood, era or artist…" else "Describe the song - lyrics, sound, where you heard it…",
            )
        }

        if (uiState.mode == AskMode.IDENTIFY && uiState.errorMessage != null) {
            item(key = "identify-error") {
                InfoBanner(
                    text = uiState.errorMessage.orEmpty(),
                    icon = Icons.Rounded.Refresh,
                    tint = colors.danger,
                    modifier = Modifier.padding(horizontal = Spacing.gutter, vertical = Spacing.sm),
                )
            }
        }

        when {
            showIdle || uiState.mode == AskMode.IDENTIFY -> {
                item(key = "suggestions-header") {
                    SectionHeader(title = "Try asking", subtitle = if (uiState.mode == AskMode.DISCOVER) "Tap a prompt to run it" else "AI figures out the exact song")
                }
                item(key = "suggestions") {
                    FlowRow(
                        Modifier.padding(horizontal = Spacing.gutter),
                        horizontalArrangement = Arrangement.spacedBy(Spacing.sm),
                        verticalArrangement = Arrangement.spacedBy(Spacing.sm),
                    ) {
                        (if (uiState.mode == AskMode.DISCOVER) DiscoverPrompts else IdentifyPrompts).forEach { prompt ->
                            SuggestionPill(
                                label = prompt,
                                icon = Icons.Rounded.AutoAwesome,
                                onClick = {
                                    viewModel.onInputChanged(prompt)
                                    if (uiState.canAsk) send()
                                },
                            )
                        }
                    }
                }
                if (uiState.mode == AskMode.DISCOVER && recents.isNotEmpty()) {
                    item(key = "recent-header") { SectionHeader(title = "Recent prompts", actionLabel = "Clear", onAction = viewModel::clearRecentPrompts) }
                    item(key = "recents") {
                        Column {
                            recents.forEach { prompt ->
                                Row(
                                    Modifier.fillMaxWidth().heightIn(min = 48.dp).pressable(onClick = { viewModel.discover(prompt) }).padding(horizontal = Spacing.gutter),
                                    verticalAlignment = Alignment.CenterVertically,
                                ) {
                                    Icon(Icons.Rounded.History, contentDescription = null, tint = colors.textLow, modifier = Modifier.size(20.dp))
                                    Spacer(Modifier.width(Spacing.lg))
                                    Text(prompt, style = MaterialTheme.typography.bodyLarge, color = colors.textHigh, maxLines = 1, overflow = TextOverflow.Ellipsis, modifier = Modifier.weight(1f))
                                    Icon(Icons.AutoMirrored.Rounded.ArrowForward, contentDescription = null, tint = colors.textLow, modifier = Modifier.size(18.dp))
                                }
                            }
                        }
                    }
                }
                item(key = "search-direct") {
                    Row(
                        Modifier.fillMaxWidth().padding(top = Spacing.lg),
                        horizontalArrangement = Arrangement.Center,
                    ) {
                        TonalButton(text = "Just search directly instead", icon = Icons.Rounded.Search, onClick = { navigator.openSearch() }, container = colors.surface)
                    }
                }
            }
            uiState.isLoading -> item(key = "thinking") { AiThinking(onDevice = uiState.onDevice) }
            uiState.errorMessage != null -> item(key = "error") {
                ErrorState(title = "The AI couldn't answer", message = uiState.errorMessage.orEmpty(), onRetry = viewModel::retry)
            }
            recs != null -> {
                item(key = "summary") {
                    ResultsSummary(
                        prompt = uiState.lastPrompt.orEmpty(),
                        summary = recs.summary,
                        onDownloadAll = {
                            notifications?.requestIfNeeded()
                            val n = viewModel.downloadAll()
                            scope.launch { snackbar.showSnackbar(if (n == 0) "Nothing new to download" else "Downloading $n songs") }
                        },
                        onSaveAll = { showSaveAll = true },
                        onNewSearch = viewModel::clearResults,
                    )
                }
                itemsIndexed(recs.songs, key = { _, rec -> rec.key }) { index, rec ->
                    val match = matches[rec.key]
                    val candidate = (match as? MatchState.Found)?.candidate
                    val availability = availabilityOf(candidate?.videoId, songsByVideo, downloadsByVideo)
                    RecommendationCard(
                        index = index,
                        rec = rec,
                        match = match,
                        artworkUrl = (availability as? Availability.InLibrary)?.song?.thumbnailUrl ?: candidate?.thumbnailUrl,
                        trailing = {
                            if (match is MatchState.Found) {
                                DownloadActionButton(
                                    availability = availability,
                                    title = rec.title,
                                    onDownload = { notifications?.requestIfNeeded(); viewModel.download(rec) },
                                    onPlay = viewModel::play,
                                    onCancel = viewModel::cancel,
                                    onRetry = { notifications?.requestIfNeeded(); viewModel.retryDownload(it) },
                                )
                            }
                        },
                        onMore = { menuFor = rec },
                        modifier = Modifier.animateItem(),
                    )
                }
                item(key = "refine") {
                    Row(Modifier.fillMaxWidth().padding(top = Spacing.lg), horizontalArrangement = Arrangement.Center) {
                        TonalButton(text = "Regenerate", icon = Icons.Rounded.Refresh, onClick = viewModel::retry)
                    }
                }
            }
        }
    }

    menuFor?.let { rec ->
        val found = matches[rec.key] is MatchState.Found
        ActionSheet(
            title = rec.title,
            subtitle = rec.artist.ifBlank { null },
            artworkUrl = (matches[rec.key] as? MatchState.Found)?.candidate?.thumbnailUrl,
            actions = buildList {
                if (found) {
                    add(SheetAction("Download to library", Icons.Rounded.Download) { notifications?.requestIfNeeded(); viewModel.download(rec) })
                    add(SheetAction("Download to playlist…", Icons.AutoMirrored.Rounded.PlaylistAdd) { playlistFor = rec })
                }
                add(SheetAction("Pick a different version", Icons.Rounded.Compare) {
                    viewModel.pickVersion(rec)
                    navigator.openCandidatePicker()
                })
                add(SheetAction("More like this", Icons.Rounded.AutoAwesome) {
                    viewModel.discover("Songs similar to ${rec.title}${if (rec.artist.isNotBlank()) " by ${rec.artist}" else ""}")
                })
                if (rec.artist.isNotBlank()) add(SheetAction("Search ${rec.artist}", Icons.Rounded.Search) { navigator.openSearch(rec.artist) })
            },
            onDismiss = { menuFor = null },
        )
    }
    playlistFor?.let { rec ->
        PlaylistPickerSheet(
            title = "Download to playlist",
            playlists = playlists,
            onPick = { notifications?.requestIfNeeded(); viewModel.download(rec, it.id) },
            onCreateAndPick = { notifications?.requestIfNeeded(); viewModel.downloadToNewPlaylist(rec, it) },
            onDismiss = { playlistFor = null },
        )
    }
    if (showSaveAll) {
        NameDialog(
            title = "Save as playlist",
            confirmLabel = "Save",
            initial = uiState.lastPrompt.orEmpty().replaceFirstChar { it.uppercase() }.take(40),
            onConfirm = { name ->
                showSaveAll = false
                notifications?.requestIfNeeded()
                viewModel.saveAllAsPlaylist(name)
                scope.launch { snackbar.showSnackbar("Saving to “$name” - songs download in the background") }
            },
            onDismiss = { showSaveAll = false },
        )
    }
}

@Composable
private fun AiHero(
    compact: Boolean,
    engineLabel: String?,
    onDevice: Boolean,
    onEngineClick: () -> Unit,
    onBack: (() -> Unit)? = null,
) {
    val colors = MusicTheme.colors
    Box(
        Modifier
            .fillMaxWidth()
            .accentGlow(colors.accentGlow.copy(alpha = 0.45f), centerFraction = Offset(0.85f, 0.1f), radiusFraction = 0.9f)
            .accentGlow(colors.accentSecondary.copy(alpha = 0.18f), centerFraction = Offset(0.1f, 0.6f), radiusFraction = 0.7f)
            .animateContentSize(),
    ) {
        Column(
            Modifier
                .fillMaxWidth()
                .statusBarsPadding()
                .padding(start = Spacing.gutter, end = Spacing.gutter, top = Spacing.lg, bottom = Spacing.sm),
        ) {
            Row(verticalAlignment = Alignment.CenterVertically) {
                if (onBack != null) {
                    CircleIconButton(
                        Icons.AutoMirrored.Rounded.ArrowBack,
                        "Back",
                        onClick = onBack,
                        modifier = Modifier.padding(end = Spacing.xs),
                    )
                }
                Box(Modifier.size(28.dp).clip(Shapes.pill).background(colors.accentGradient), contentAlignment = Alignment.Center) {
                    Icon(Icons.Rounded.AutoAwesome, contentDescription = null, tint = colors.onAccent, modifier = Modifier.size(16.dp))
                }
                Spacer(Modifier.width(Spacing.sm))
                Text("AI DISCOVERY", style = EyebrowStyle, color = colors.accentSecondary)
                Spacer(Modifier.weight(1f))
                if (engineLabel != null) {
                    // Which brain is answering; tap to manage it.
                    Row(
                        Modifier
                            .widthIn(max = 180.dp)
                            .clip(Shapes.pill)
                            .background(colors.surfaceRaised)
                            .pressable(onClick = onEngineClick, onClickLabel = "Manage AI engine")
                            .padding(horizontal = Spacing.md, vertical = 6.dp),
                        verticalAlignment = Alignment.CenterVertically,
                    ) {
                        Icon(
                            if (onDevice) Icons.Rounded.Memory else Icons.Rounded.Cloud,
                            contentDescription = null,
                            tint = colors.textMedium,
                            modifier = Modifier.size(14.dp),
                        )
                        Spacer(Modifier.width(6.dp))
                        Text(
                            engineLabel,
                            style = MaterialTheme.typography.labelMedium,
                            color = colors.textMedium,
                            maxLines = 1,
                            overflow = TextOverflow.Ellipsis,
                        )
                    }
                }
            }
            Spacer(Modifier.height(Spacing.sm))
            if (compact) {
                Text("Ask AI", style = MaterialTheme.typography.displaySmall, color = colors.textHigh, modifier = Modifier.semantics { heading() })
            } else {
                Text(
                    "What do you want\nto hear?",
                    style = MaterialTheme.typography.displaySmall,
                    color = colors.textHigh,
                    modifier = Modifier.semantics { heading() },
                )
                Spacer(Modifier.height(Spacing.xs))
                Text(
                    "Describe a mood, a moment, or a song you love - get real tracks and why they fit.",
                    style = MaterialTheme.typography.bodyMedium,
                    color = colors.textMedium,
                )
            }
        }
    }
}

/** Multi-line prompt box with a gradient focus ring and a round send button. */
@Composable
private fun PromptComposer(
    value: String,
    onValueChange: (String) -> Unit,
    onSend: () -> Unit,
    loading: Boolean,
    enabled: Boolean,
    placeholder: String,
) {
    val colors = MusicTheme.colors
    val interaction = remember { MutableInteractionSource() }
    val focused by interaction.collectIsFocusedAsState()
    val ring by animateColorAsState(if (focused) colors.accent else colors.hairline, label = "composerRing")
    val canSend = enabled && !loading && value.isNotBlank()
    Box(
        Modifier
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
                onValueChange = { if (it.length <= MAX_PROMPT) onValueChange(it) },
                enabled = enabled,
                interactionSource = interaction,
                textStyle = MaterialTheme.typography.bodyLarge.copy(color = colors.textHigh),
                cursorBrush = SolidColor(colors.accent),
                keyboardOptions = KeyboardOptions(imeAction = ImeAction.Send, capitalization = KeyboardCapitalization.Sentences),
                keyboardActions = KeyboardActions(onSend = { if (canSend) onSend() }),
                maxLines = 5,
                modifier = Modifier.fillMaxWidth().heightIn(min = 56.dp).padding(end = Spacing.sm).trackTextInputFocus(),
                decorationBox = { inner ->
                    Box {
                        if (value.isEmpty()) Text(placeholder, style = MaterialTheme.typography.bodyLarge, color = colors.textLow)
                        inner()
                    }
                },
            )
            Row(Modifier.fillMaxWidth(), verticalAlignment = Alignment.CenterVertically) {
                Text(
                    if (value.isNotEmpty()) "${value.length}/$MAX_PROMPT" else "",
                    style = MaterialTheme.typography.labelSmall,
                    color = colors.textLow,
                    modifier = Modifier.weight(1f),
                )
                SendButton(enabled = canSend, loading = loading, onClick = onSend)
            }
        }
    }
}

@Composable
private fun SendButton(enabled: Boolean, loading: Boolean, onClick: () -> Unit) {
    val colors = MusicTheme.colors
    Box(
        Modifier
            .size(44.dp)
            .clip(Shapes.pill)
            .background(if (enabled || loading) colors.accentGradient else SolidColor(colors.surfaceHighest))
            .pressable(onClick = onClick, enabled = enabled, pressedScale = 0.88f, role = Role.Button)
            .semantics { contentDescription = "Send prompt" },
        contentAlignment = Alignment.Center,
    ) {
        AnimatedContent(loading, transitionSpec = { fadeIn() togetherWith fadeOut() }, label = "send") { isLoading ->
            if (isLoading) {
                val spin = rememberInfiniteTransition(label = "sendSpin")
                val angle by spin.animateFloat(0f, 360f, infiniteRepeatable(tween(900, easing = LinearEasing)), label = "a")
                Icon(Icons.Rounded.AutoAwesome, contentDescription = null, tint = colors.onAccent, modifier = Modifier.size(20.dp).graphicsLayer { rotationZ = angle })
            } else {
                Icon(Icons.Rounded.ArrowUpward, contentDescription = null, tint = if (enabled) colors.onAccent else colors.textLow)
            }
        }
    }
}

/** Polished loading state: a rotating gradient orb, cycling status lines, and skeleton cards. */
@Composable
private fun AiThinking(onDevice: Boolean) {
    val colors = MusicTheme.colors
    val transition = rememberInfiniteTransition(label = "thinking")
    val rotation by transition.animateFloat(0f, 360f, infiniteRepeatable(tween(2400, easing = LinearEasing)), label = "orbRot")
    val pulse by transition.animateFloat(0.85f, 1.1f, infiniteRepeatable(tween(900), RepeatMode.Reverse), label = "orbPulse")
    var line by remember { mutableIntStateOf(0) }
    LaunchedEffect(Unit) {
        while (true) {
            delay(1500)
            line = (line + 1) % ThinkingLines.size
        }
    }
    Column(Modifier.fillMaxWidth().padding(top = Spacing.xl), horizontalAlignment = Alignment.CenterHorizontally) {
        Box(Modifier.size(96.dp), contentAlignment = Alignment.Center) {
            Box(
                Modifier
                    .size(96.dp)
                    .graphicsLayer { scaleX = pulse; scaleY = pulse }
                    .accentGlow(colors.accentGlow, centerFraction = Offset(0.5f, 0.5f), radiusFraction = 0.6f),
            )
            Canvas(Modifier.size(64.dp).graphicsLayer { rotationZ = rotation }) {
                drawCircle(
                    brush = Brush.sweepGradient(listOf(colors.accent, colors.accentSecondary, Color.Transparent, colors.accent)),
                    style = Stroke(width = 4.dp.toPx()),
                )
            }
            Icon(Icons.Rounded.AutoAwesome, contentDescription = null, tint = colors.accent, modifier = Modifier.size(26.dp))
        }
        Spacer(Modifier.height(Spacing.md))
        AnimatedContent(
            targetState = ThinkingLines[line],
            transitionSpec = { (slideInVertically { it / 2 } + fadeIn()) togetherWith (slideOutVertically { -it / 2 } + fadeOut()) },
            label = "thinkingLine",
        ) { text ->
            Text(
                text,
                style = MaterialTheme.typography.titleSmall,
                color = colors.textMedium,
                modifier = Modifier.semantics { liveRegion = LiveRegionMode.Polite },
            )
        }
        if (onDevice) {
            Spacer(Modifier.height(Spacing.xs))
            Text(
                "Running on your phone - this can take 10-30 seconds",
                style = MaterialTheme.typography.bodySmall,
                color = colors.textLow,
            )
        }
        Spacer(Modifier.height(Spacing.xl))
        repeat(3) {
            Row(Modifier.fillMaxWidth().padding(horizontal = Spacing.gutter, vertical = Spacing.sm), verticalAlignment = Alignment.CenterVertically) {
                Box(Modifier.size(64.dp).shimmer(Shapes.artworkSmall))
                Spacer(Modifier.width(Spacing.md))
                Column(Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(Spacing.sm)) {
                    Box(Modifier.fillMaxWidth(0.6f).height(14.dp).shimmer(RoundedCornerShape(4.dp)))
                    Box(Modifier.fillMaxWidth(0.35f).height(12.dp).shimmer(RoundedCornerShape(4.dp)))
                    Box(Modifier.fillMaxWidth(0.9f).height(10.dp).shimmer(RoundedCornerShape(4.dp)))
                }
            }
        }
    }
}

@Composable
private fun ResultsSummary(
    prompt: String,
    summary: String,
    onDownloadAll: () -> Unit,
    onSaveAll: () -> Unit,
    onNewSearch: () -> Unit,
) {
    val colors = MusicTheme.colors
    Column(
        Modifier
            .padding(horizontal = Spacing.gutter, vertical = Spacing.md)
            .fillMaxWidth()
            .clip(Shapes.card)
            .background(Brush.linearGradient(listOf(colors.accent.copy(alpha = 0.22f), colors.surface)))
            .padding(Spacing.lg),
    ) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            Text("FOR “${prompt.uppercase()}”", style = EyebrowStyle, color = colors.accentSecondary, maxLines = 1, overflow = TextOverflow.Ellipsis, modifier = Modifier.weight(1f))
            CircleIconButton(Icons.Rounded.Close, "Clear results", onClick = onNewSearch, tint = colors.textMedium, iconSize = 20.dp, size = 40.dp)
        }
        if (summary.isNotBlank()) {
            Text(summary, style = MaterialTheme.typography.titleMedium, color = colors.textHigh)
            Spacer(Modifier.height(Spacing.md))
        }
        Row(horizontalArrangement = Arrangement.spacedBy(Spacing.sm)) {
            GradientButton(text = "Download all", icon = Icons.Rounded.Download, onClick = onDownloadAll, modifier = Modifier.weight(1f), contentPadding = PaddingValues(horizontal = Spacing.md, vertical = Spacing.sm))
            TonalButton(text = "Save playlist", icon = Icons.AutoMirrored.Rounded.PlaylistAdd, onClick = onSaveAll, modifier = Modifier.weight(1f), contentPadding = PaddingValues(horizontal = Spacing.md, vertical = Spacing.sm))
        }
    }
}

@Composable
private fun RecommendationCard(
    index: Int,
    rec: SongRecommendation,
    match: MatchState?,
    artworkUrl: String?,
    trailing: @Composable () -> Unit,
    onMore: () -> Unit,
    modifier: Modifier = Modifier,
) {
    val colors = MusicTheme.colors
    var visible by remember { mutableStateOf(false) }
    LaunchedEffect(Unit) { visible = true }
    AnimatedVisibility(
        visible = visible,
        enter = fadeIn(tween(300, delayMillis = index * 60)) + slideInVertically(tween(350, delayMillis = index * 60)) { it / 3 },
        modifier = modifier,
    ) {
        Row(
            Modifier
                .fillMaxWidth()
                .pressable(onClick = onMore, onLongClick = onMore, pressedScale = 0.985f, onClickLabel = "Options")
                .padding(start = Spacing.gutter, end = Spacing.md, top = Spacing.sm, bottom = Spacing.sm),
            verticalAlignment = Alignment.Top,
        ) {
            Box(Modifier.size(64.dp)) {
                if (match == null || match == MatchState.Resolving) {
                    Box(Modifier.size(64.dp).shimmer(Shapes.artworkSmall))
                } else {
                    Artwork(url = artworkUrl, seed = rec.title, size = 64.dp)
                }
                Box(
                    Modifier
                        .align(Alignment.TopStart)
                        .padding(4.dp)
                        .size(20.dp)
                        .clip(Shapes.pill)
                        .background(colors.mediaScrim.copy(alpha = 0.6f)),
                    contentAlignment = Alignment.Center,
                ) {
                    Text("${index + 1}", style = MaterialTheme.typography.labelSmall, color = colors.onMedia)
                }
            }
            Spacer(Modifier.width(Spacing.md))
            Column(Modifier.weight(1f)) {
                Text(rec.title, style = MaterialTheme.typography.titleMedium, color = colors.textHigh, maxLines = 1, overflow = TextOverflow.Ellipsis)
                Text(rec.artist.ifBlank { "Unknown artist" }, style = MaterialTheme.typography.bodyMedium, color = colors.textMedium, maxLines = 1, overflow = TextOverflow.Ellipsis)
                if (rec.reason.isNotBlank()) {
                    Spacer(Modifier.height(4.dp))
                    Row(verticalAlignment = Alignment.Top) {
                        Icon(Icons.Rounded.AutoAwesome, contentDescription = null, tint = colors.accentSecondary, modifier = Modifier.size(12.dp).padding(top = 2.dp))
                        Spacer(Modifier.width(4.dp))
                        Text(rec.reason, style = MaterialTheme.typography.bodySmall, fontStyle = FontStyle.Italic, color = colors.textMedium, maxLines = 3, overflow = TextOverflow.Ellipsis)
                    }
                }
                if (match == MatchState.NotFound) {
                    Text("Couldn't find this one - tap to pick a version", style = MaterialTheme.typography.labelSmall, color = colors.warning)
                }
            }
            Spacer(Modifier.width(Spacing.sm))
            Box(Modifier.padding(top = Spacing.sm)) { trailing() }
        }
    }
}
