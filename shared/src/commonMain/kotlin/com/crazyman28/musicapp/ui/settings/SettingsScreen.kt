package com.crazyman28.musicapp.ui.settings

import androidx.compose.foundation.selection.selectableGroup
import androidx.compose.material.icons.rounded.BrightnessAuto
import androidx.compose.material.icons.rounded.Contrast
import androidx.compose.material.icons.rounded.DarkMode
import androidx.compose.material.icons.rounded.LightMode
import com.crazyman28.musicapp.data.settings.ThemeMode
import com.crazyman28.musicapp.ui.components.PillChip
import com.crazyman28.musicapp.util.todayDateString
import androidx.compose.animation.AnimatedContent
import androidx.compose.animation.AnimatedVisibility
import androidx.compose.animation.animateColorAsState
import androidx.compose.animation.expandVertically
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.animation.shrinkVertically
import androidx.compose.animation.togetherWith
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ColumnScope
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
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.rounded.KeyboardArrowRight
import androidx.compose.material.icons.rounded.AutoAwesome
import androidx.compose.material.icons.rounded.Cloud
import androidx.compose.material.icons.rounded.WifiOff
import androidx.compose.material.icons.rounded.Check
import androidx.compose.material.icons.rounded.CheckCircle
import androidx.compose.material.icons.rounded.CleaningServices
import androidx.compose.material.icons.rounded.ErrorOutline
import androidx.compose.material.icons.rounded.ExpandMore
import androidx.compose.material.icons.rounded.FileDownload
import androidx.compose.material.icons.rounded.FileUpload
import androidx.compose.material.icons.rounded.Folder
import androidx.compose.material.icons.rounded.NotificationsActive
import androidx.compose.material.icons.rounded.NotificationsOff
import androidx.compose.material.icons.rounded.Gradient
import androidx.compose.material.icons.rounded.Headphones
import androidx.compose.material.icons.rounded.Info
import androidx.compose.material.icons.rounded.Lock
import androidx.compose.material.icons.rounded.Memory
import androidx.compose.material.icons.rounded.NetworkCheck
import androidx.compose.material.icons.rounded.Palette
import androidx.compose.material.icons.rounded.Save
import androidx.compose.material.icons.rounded.SmartDisplay
import androidx.compose.material.icons.rounded.StopCircle
import androidx.compose.material.icons.rounded.Storage
import androidx.compose.material.icons.rounded.Sync
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.DropdownMenu
import androidx.compose.material3.DropdownMenuItem
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Switch
import androidx.compose.material3.SwitchDefaults
import androidx.compose.material3.Text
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
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.platform.LocalFocusManager
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.heading
import androidx.compose.ui.semantics.selected
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import org.koin.compose.viewmodel.koinViewModel
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import com.crazyman28.musicapp.ui.common.LocalNotificationPermission
import com.crazyman28.musicapp.ui.common.rememberCreateDocumentPicker
import com.crazyman28.musicapp.ui.common.rememberOpenDocumentPicker
import com.crazyman28.musicapp.ui.components.AppTextField
import com.crazyman28.musicapp.ui.components.ProgressRing
import com.crazyman28.musicapp.ui.components.GradientButton
import com.crazyman28.musicapp.ui.components.InfoBanner
import com.crazyman28.musicapp.ui.components.LargeHeader
import com.crazyman28.musicapp.ui.components.TonalButton
import com.crazyman28.musicapp.ui.components.pressable
import com.crazyman28.musicapp.data.settings.AiEngine
import com.crazyman28.musicapp.data.ai.onDeviceAiSupported
import com.crazyman28.musicapp.ui.shell.LocalAppNavigator
import com.crazyman28.musicapp.data.sync.SyncController
import com.crazyman28.musicapp.ui.shell.LocalBottomChromePadding
import com.crazyman28.musicapp.ui.shell.LocalSnackbarHost
import com.crazyman28.musicapp.ui.theme.AccentOption
import com.crazyman28.musicapp.ui.theme.EyebrowStyle
import com.crazyman28.musicapp.ui.theme.MusicTheme
import com.crazyman28.musicapp.ui.theme.Shapes
import com.crazyman28.musicapp.ui.theme.Spacing
import kotlinx.coroutines.launch
import org.koin.compose.koinInject

@Composable
fun SettingsScreen(
    modifier: Modifier = Modifier,
    viewModel: SettingsViewModel = koinViewModel(),
) {
    val uiState by viewModel.uiState.collectAsStateWithLifecycle()
    val accent by viewModel.accent.collectAsStateWithLifecycle()
    val themeMode by viewModel.themeMode.collectAsStateWithLifecycle()
    val backdrop by viewModel.artworkBackdrop.collectAsStateWithLifecycle()
    val aiEngine by viewModel.aiEngine.collectAsStateWithLifecycle()
    val localModel by viewModel.activeLocalModel.collectAsStateWithLifecycle()
    val navigator = LocalAppNavigator.current
    val syncConnection by koinInject<SyncController>().connection.collectAsStateWithLifecycle()
    val snackbar = LocalSnackbarHost.current
    val focusManager = LocalFocusManager.current
    val scope = rememberCoroutineScope()
    val colors = MusicTheme.colors

    fun toast(text: String) = scope.launch { snackbar.showSnackbar(text) }

    val backupBusy by viewModel.backupBusy.collectAsStateWithLifecycle()
    val notifications = LocalNotificationPermission.current
    LaunchedEffect(viewModel) { viewModel.messages.collect { snackbar.showSnackbar(it) } }

    // Backup goes wherever the user picks (Downloads, Drive...) via the system file picker.
    val exportLauncher = rememberCreateDocumentPicker { fileRef ->
        if (fileRef != null) viewModel.exportLibrary(fileRef)
    }
    val importLauncher = rememberOpenDocumentPicker { fileRef ->
        if (fileRef != null) {
            notifications?.requestIfNeeded()
            viewModel.importLibrary(fileRef)
        }
    }

    LazyColumn(
        modifier = modifier.fillMaxSize(),
        contentPadding = PaddingValues(bottom = LocalBottomChromePadding.current + Spacing.xl),
    ) {
        item(key = "header") { LargeHeader(title = "Settings") }
        item(key = "security") {
            InfoBanner(
                text = "API keys are encrypted and stored only on this device - never uploaded anywhere else.",
                icon = Icons.Rounded.Lock,
                tint = colors.success,
                modifier = Modifier.padding(horizontal = Spacing.gutter, vertical = Spacing.sm),
            )
        }

        // ---- AI engine -----------------------------------------------------------------------
        if (onDeviceAiSupported()) {
        item(key = "engine") {
            SettingsSection(title = "AI engine") {
                AiEngine.entries.forEachIndexed { i, option ->
                    if (i > 0) Hairline()
                    SettingsRow(
                        icon = if (option == AiEngine.CLOUD) Icons.Rounded.Cloud else Icons.Rounded.WifiOff,
                        title = option.label,
                        subtitle = when (option) {
                            AiEngine.CLOUD -> "Best answers · needs internet and the API key below"
                            AiEngine.ON_DEVICE -> localModel?.let { "Offline on your phone · ${it.name}" } ?: "Offline on your phone · no model yet"
                        },
                        onClick = { viewModel.setAiEngine(option) },
                        trailing = { EngineRadio(selected = aiEngine == option) },
                    )
                }
                Hairline()
                SettingsRow(
                    icon = Icons.Rounded.Memory,
                    title = "On-device models",
                    subtitle = localModel?.let { "Using ${it.name}" } ?: "Download a model to use AI offline",
                    onClick = { navigator.openModels() },
                    trailing = { Icon(Icons.AutoMirrored.Rounded.KeyboardArrowRight, contentDescription = null, tint = colors.textLow) },
                )
            }
        }
        }

        // ---- AI provider ---------------------------------------------------------------------
        item(key = "ai") {
            SettingsSection(title = "AI provider") {
                ProviderHeader(
                    icon = Icons.Rounded.AutoAwesome,
                    name = "Mistral AI",
                    description = "Powers AI discovery and “Name that song” when the engine is set to Cloud.",
                    configured = uiState.savedMistralKey.isNotBlank(),
                    configuredLabel = "Connected",
                    missingLabel = "Not set up",
                )
                KeyEditor(
                    label = "API key",
                    placeholder = "Paste your Mistral key",
                    value = uiState.mistralApiKey,
                    onValueChange = viewModel::onMistralKeyChanged,
                    dirty = uiState.mistralDirty,
                    configured = uiState.savedMistralKey.isNotBlank(),
                    test = uiState.mistralTest,
                    onSave = {
                        viewModel.saveMistralKey(); focusManager.clearFocus(); toast(if (uiState.mistralApiKey.isBlank()) "Mistral key removed" else "Mistral key saved")
                    },
                    onTest = { focusManager.clearFocus(); viewModel.testMistral() },
                    onRemove = { viewModel.removeMistralKey(); toast("Mistral key removed") },
                    helper = "Get one at console.mistral.ai → API keys.",
                )
                Box(Modifier.padding(horizontal = Spacing.lg).fillMaxWidth().height(1.dp).background(colors.hairline))
                ModelPicker(
                    selected = uiState.mistralModel,
                    options = uiState.availableModels,
                    onSelect = { viewModel.onMistralModelChanged(it); toast("Model set to $it") },
                )
            }
        }

        // ---- Search / YouTube ----------------------------------------------------------------
        item(key = "youtube") {
            SettingsSection(title = "Search") {
                ProviderHeader(
                    icon = Icons.Rounded.SmartDisplay,
                    name = "YouTube Data API",
                    description = "Optional. Without a key, search runs on-device with no quota - slightly slower, just as good.",
                    configured = uiState.savedYoutubeKey.isNotBlank(),
                    configuredLabel = "Connected",
                    missingLabel = "On-device search",
                    missingIsOk = true,
                )
                KeyEditor(
                    label = "API key (optional)",
                    placeholder = "Paste your YouTube Data API v3 key",
                    value = uiState.youtubeApiKey,
                    onValueChange = viewModel::onYoutubeKeyChanged,
                    dirty = uiState.youtubeDirty,
                    configured = uiState.savedYoutubeKey.isNotBlank(),
                    test = uiState.youtubeTest,
                    onSave = { viewModel.saveYoutubeKey(); focusManager.clearFocus(); toast("YouTube key saved") },
                    onTest = { focusManager.clearFocus(); viewModel.testYoutube() },
                    onRemove = { viewModel.removeYoutubeKey(); toast("Using on-device search") },
                    helper = "If the daily quota runs out, the app falls back to on-device search automatically.",
                )
            }
        }

        // ---- Downloads -----------------------------------------------------------------------
        item(key = "downloads") {
            SettingsSection(title = "Downloads") {
                SettingsRow(
                    icon = Icons.Rounded.Storage,
                    title = "Storage used",
                    subtitle = uiState.storageBytes?.let(::formatBytes) ?: "Calculating…",
                )
                Hairline()
                SettingsRow(
                    icon = Icons.Rounded.Folder,
                    title = "Location",
                    subtitle = "App storage - no permissions needed; removed if the app is uninstalled",
                )
                Hairline()
                SettingsRow(
                    icon = Icons.Rounded.CleaningServices,
                    title = "Clear finished download history",
                    subtitle = "Removes finished and failed download cards. Songs stay in your library.",
                    onClick = { viewModel.clearFinishedDownloads(); toast("Download history cleared") },
                )
            }
        }

        // ---- Sync ------------------------------------------------------------------------------
        item(key = "sync") {
            SettingsSection(title = "Sync") {
                SettingsRow(
                    icon = Icons.Rounded.Sync,
                    title = "Sync across devices",
                    subtitle = syncConnection?.let { "Connected to ${it.hubName}" }
                        ?: "Keep songs, playlists and likes the same on your phone, computers and a relay",
                    onClick = { navigator.openSync() },
                    trailing = {
                        if (syncConnection != null) {
                            Icon(Icons.Rounded.CheckCircle, contentDescription = "Connected", tint = colors.success)
                        } else {
                            Icon(Icons.AutoMirrored.Rounded.KeyboardArrowRight, contentDescription = null, tint = colors.textLow)
                        }
                    },
                )
            }
        }

        // ---- Playback ------------------------------------------------------------------------
        // ---- Backup ----------------------------------------------------------------------------
        item(key = "backup") {
            SettingsSection(title = "Library backup") {
                SettingsRow(
                    icon = Icons.Rounded.FileDownload,
                    title = "Export library",
                    subtitle = "Save your songs, playlists and likes to a file you can keep or move to another phone",
                    onClick = { if (!backupBusy) exportLauncher.launch("music-library-${todayDateString()}.json") },
                    trailing = if (backupBusy) {
                        { ProgressRing(progress = null, size = 22.dp, strokeWidth = 2.dp) }
                    } else {
                        null
                    },
                )
                Hairline()
                SettingsRow(
                    icon = Icons.Rounded.FileUpload,
                    title = "Import library",
                    subtitle = "Restore playlists from a backup file - missing songs download automatically",
                    onClick = { if (!backupBusy) importLauncher.launch(listOf("application/json", "text/plain", "application/octet-stream")) },
                )
            }
        }

        // ---- Notifications -----------------------------------------------------------------------
        if (notifications != null) {
            item(key = "notifications") {
                SettingsSection(title = "Notifications") {
                    SettingsRow(
                        icon = if (notifications.granted) Icons.Rounded.NotificationsActive else Icons.Rounded.NotificationsOff,
                        title = "Download notifications",
                        subtitle = if (notifications.granted) "On - progress shows while songs download"
                        else "Off - turn on to see download progress",
                        onClick = if (notifications.granted) null else ({ notifications.fix() }),
                        trailing = {
                            if (notifications.granted) {
                                Icon(Icons.Rounded.CheckCircle, contentDescription = "Allowed", tint = colors.success)
                            } else {
                                Text("Turn on", style = MaterialTheme.typography.labelLarge, color = colors.accentSecondary)
                            }
                        },
                    )
                }
            }
        }

        item(key = "playback") {
            SettingsSection(title = "Playback") {
                SettingsRow(
                    icon = Icons.Rounded.Headphones,
                    title = "Pause when headphones disconnect",
                    subtitle = "Always on",
                )
                Hairline()
                SettingsRow(
                    icon = Icons.Rounded.StopCircle,
                    title = "Stop playback",
                    subtitle = "Stops the music and clears the queue",
                    onClick = { viewModel.stopPlayback(); toast("Playback stopped") },
                )
            }
        }

        item(key = "discord") { DiscordSettingsSection() }

        // ---- Appearance ----------------------------------------------------------------------
        item(key = "appearance") {
            SettingsSection(title = "Appearance") {
                Column(Modifier.padding(horizontal = Spacing.lg, vertical = Spacing.md)) {
                    Row(verticalAlignment = Alignment.CenterVertically) {
                        RowIcon(Icons.Rounded.Contrast)
                        Spacer(Modifier.width(Spacing.md))
                        Column(Modifier.weight(1f)) {
                            Text("Theme", style = MaterialTheme.typography.titleSmall, color = colors.textHigh)
                            Text(
                                if (themeMode == ThemeMode.SYSTEM) "Follows your device's light or dark setting" else themeMode.label,
                                style = MaterialTheme.typography.bodySmall,
                                color = colors.textMedium,
                            )
                        }
                    }
                    Spacer(Modifier.height(Spacing.md))
                    Row(
                        horizontalArrangement = Arrangement.spacedBy(Spacing.sm),
                        modifier = Modifier.padding(start = 48.dp).selectableGroup(),
                    ) {
                        ThemeMode.entries.forEach { mode ->
                            PillChip(
                                label = mode.label,
                                selected = themeMode == mode,
                                onClick = { viewModel.setThemeMode(mode) },
                                icon = when (mode) {
                                    ThemeMode.SYSTEM -> Icons.Rounded.BrightnessAuto
                                    ThemeMode.LIGHT -> Icons.Rounded.LightMode
                                    ThemeMode.DARK -> Icons.Rounded.DarkMode
                                },
                            )
                        }
                    }
                }
                Hairline()
                Column(Modifier.padding(horizontal = Spacing.lg, vertical = Spacing.md)) {
                    Row(verticalAlignment = Alignment.CenterVertically) {
                        RowIcon(Icons.Rounded.Palette)
                        Spacer(Modifier.width(Spacing.md))
                        Column(Modifier.weight(1f)) {
                            Text("Accent color", style = MaterialTheme.typography.titleSmall, color = colors.textHigh)
                            Text(AccentOption.fromName(accent).label, style = MaterialTheme.typography.bodySmall, color = colors.textMedium)
                        }
                    }
                    Spacer(Modifier.height(Spacing.md))
                    Row(horizontalArrangement = Arrangement.spacedBy(Spacing.md), modifier = Modifier.padding(start = 48.dp)) {
                        AccentOption.entries.forEach { option ->
                            AccentSwatch(option, selected = AccentOption.fromName(accent) == option, onClick = { viewModel.setAccent(option.name) })
                        }
                    }
                }
                Hairline()
                SettingsRow(
                    icon = Icons.Rounded.Gradient,
                    title = "Artwork-tinted player",
                    subtitle = "Color the player background from the album art",
                    onClick = { viewModel.setArtworkBackdrop(!backdrop) },
                    trailing = {
                        Switch(
                            checked = backdrop,
                            onCheckedChange = viewModel::setArtworkBackdrop,
                            colors = SwitchDefaults.colors(
                                checkedThumbColor = colors.onAccent,
                                checkedTrackColor = colors.accent,
                                uncheckedThumbColor = colors.textMedium,
                                uncheckedTrackColor = colors.surfaceHighest,
                                uncheckedBorderColor = Color.Transparent,
                            ),
                        )
                    },
                )
            }
        }

        // ---- About ---------------------------------------------------------------------------
        item(key = "about") {
            SettingsSection(title = "About") {
                SettingsRow(icon = Icons.Rounded.Info, title = "Music App", subtitle = "Version ${uiState.appVersion.ifBlank { "-" }}")
                Hairline()
                SettingsRow(
                    icon = Icons.Rounded.Memory,
                    title = "How it works",
                    subtitle = "AI understands your request, search finds the best official audio, and it downloads to your phone for offline play.",
                )
                Hairline()
                SettingsRow(
                    icon = Icons.Rounded.NetworkCheck,
                    title = "Open source inside",
                    subtitle = "NewPipe Extractor · Media3 ExoPlayer · Jetpack Compose",
                )
                Hairline()
                SettingsRow(
                    icon = Icons.Rounded.Lock,
                    title = "Personal use",
                    subtitle = "Downloaded content may be copyrighted - you're responsible for how you use it.",
                )
            }
        }
    }
}

@Composable
fun SettingsSection(title: String, content: @Composable ColumnScope.() -> Unit) {
    val colors = MusicTheme.colors
    Column(Modifier.padding(horizontal = Spacing.gutter).padding(top = Spacing.xl).widthIn(max = 720.dp)) {
        Text(
            title.uppercase(),
            style = EyebrowStyle,
            color = colors.textLow,
            modifier = Modifier.padding(start = Spacing.xs, bottom = Spacing.sm).semantics { heading() },
        )
        Column(
            Modifier.fillMaxWidth().clip(Shapes.card).background(colors.surface),
            content = content,
        )
    }
}

@Composable
private fun EngineRadio(selected: Boolean) {
    val colors = MusicTheme.colors
    Box(
        Modifier
            .size(22.dp)
            .clip(Shapes.pill)
            .then(if (selected) Modifier.background(colors.accent) else Modifier.border(2.dp, colors.textLow, Shapes.pill)),
        contentAlignment = Alignment.Center,
    ) {
        if (selected) Icon(Icons.Rounded.Check, contentDescription = null, tint = MusicTheme.colors.onAccent, modifier = Modifier.size(14.dp))
    }
}

@Composable
fun Hairline() {
    Box(Modifier.padding(start = 64.dp).fillMaxWidth().height(1.dp).background(MusicTheme.colors.hairline))
}

@Composable
fun RowIcon(icon: ImageVector, tint: Color = MusicTheme.colors.accentSecondary) {
    Box(Modifier.size(36.dp).clip(Shapes.input).background(tint.copy(alpha = 0.12f)), contentAlignment = Alignment.Center) {
        Icon(icon, contentDescription = null, tint = tint, modifier = Modifier.size(20.dp))
    }
}

@Composable
fun SettingsRow(
    icon: ImageVector,
    title: String,
    subtitle: String? = null,
    onClick: (() -> Unit)? = null,
    trailing: (@Composable () -> Unit)? = null,
) {
    val colors = MusicTheme.colors
    Row(
        Modifier
            .fillMaxWidth()
            .heightIn(min = 56.dp)
            .then(if (onClick != null) Modifier.pressable(onClick = onClick, pressedScale = 0.99f) else Modifier)
            .padding(horizontal = Spacing.lg, vertical = Spacing.md),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        RowIcon(icon)
        Spacer(Modifier.width(Spacing.md))
        Column(Modifier.weight(1f)) {
            Text(title, style = MaterialTheme.typography.titleSmall, color = colors.textHigh)
            subtitle?.let { Text(it, style = MaterialTheme.typography.bodySmall, color = colors.textMedium) }
        }
        trailing?.let {
            Spacer(Modifier.width(Spacing.sm))
            it()
        }
    }
}

@Composable
private fun ProviderHeader(
    icon: ImageVector,
    name: String,
    description: String,
    configured: Boolean,
    configuredLabel: String,
    missingLabel: String,
    missingIsOk: Boolean = false,
) {
    val colors = MusicTheme.colors
    val statusColor by animateColorAsState(
        when {
            configured -> colors.success
            missingIsOk -> colors.textMedium
            else -> colors.warning
        },
        label = "providerStatus",
    )
    Column(Modifier.padding(start = Spacing.lg, end = Spacing.lg, top = Spacing.lg)) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            RowIcon(icon)
            Spacer(Modifier.width(Spacing.md))
            Text(
                name,
                style = MaterialTheme.typography.titleMedium,
                color = colors.textHigh,
                maxLines = 1,
                overflow = TextOverflow.Ellipsis,
                modifier = Modifier.weight(1f),
            )
            Spacer(Modifier.width(Spacing.sm))
            Row(
                Modifier.clip(Shapes.pill).background(statusColor.copy(alpha = 0.14f)).padding(horizontal = Spacing.sm, vertical = 4.dp),
                verticalAlignment = Alignment.CenterVertically,
            ) {
                Box(Modifier.size(6.dp).clip(CircleShape).background(statusColor))
                Spacer(Modifier.width(6.dp))
                Text(if (configured) configuredLabel else missingLabel, style = MaterialTheme.typography.labelMedium, color = statusColor, maxLines = 1)
            }
        }
        Spacer(Modifier.height(Spacing.sm))
        Text(description, style = MaterialTheme.typography.bodyMedium, color = colors.textMedium)
    }
}

/**
 * Hidden key field with show/hide, and a contextual action row: Save appears only when the field
 * differs from what's stored; Test verifies (and saves on success).
 */
@Composable
private fun KeyEditor(
    label: String,
    placeholder: String,
    value: String,
    onValueChange: (String) -> Unit,
    dirty: Boolean,
    configured: Boolean,
    test: ConnectionTest,
    onSave: () -> Unit,
    onTest: () -> Unit,
    onRemove: () -> Unit,
    helper: String,
) {
    val colors = MusicTheme.colors
    Column(Modifier.padding(start = Spacing.lg, end = Spacing.lg, top = Spacing.lg, bottom = Spacing.lg)) {
        AppTextField(
            value = value,
            onValueChange = onValueChange,
            label = label,
            placeholder = placeholder,
            secret = true,
            onImeAction = { if (dirty) onSave() },
        )
        Spacer(Modifier.height(Spacing.xs))
        Text(helper, style = MaterialTheme.typography.bodySmall, color = colors.textLow, modifier = Modifier.padding(start = Spacing.xs))

        AnimatedContent(
            targetState = test,
            transitionSpec = { fadeIn() togetherWith fadeOut() },
            label = "testResult",
        ) { t ->
            when (t) {
                is ConnectionTest.Passed -> TestLine(Icons.Rounded.CheckCircle, t.message, colors.success)
                is ConnectionTest.Failed -> TestLine(Icons.Rounded.ErrorOutline, t.message, colors.danger)
                else -> Spacer(Modifier.height(0.dp))
            }
        }

        Spacer(Modifier.height(Spacing.md))
        Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.spacedBy(Spacing.sm), verticalAlignment = Alignment.CenterVertically) {
            AnimatedVisibility(dirty, enter = fadeIn() + expandVertically(), exit = fadeOut() + shrinkVertically()) {
                GradientButton(
                    text = if (value.isBlank()) "Remove" else "Save",
                    icon = Icons.Rounded.Save,
                    onClick = onSave,
                    contentPadding = PaddingValues(horizontal = Spacing.lg, vertical = Spacing.sm),
                )
            }
            TonalButton(
                text = if (test is ConnectionTest.Running) "Testing…" else "Test connection",
                icon = Icons.Rounded.NetworkCheck,
                onClick = onTest,
                enabled = value.isNotBlank() && test !is ConnectionTest.Running,
                loading = test is ConnectionTest.Running,
                contentPadding = PaddingValues(horizontal = Spacing.lg, vertical = Spacing.sm),
            )
            if (configured && !dirty) {
                Spacer(Modifier.weight(1f))
                Text(
                    "Remove",
                    style = MaterialTheme.typography.labelLarge,
                    color = colors.danger,
                    modifier = Modifier.clip(Shapes.pill).pressable(onClick = onRemove).padding(horizontal = Spacing.md, vertical = Spacing.md),
                )
            }
        }
    }
}

@Composable
private fun TestLine(icon: ImageVector, text: String, color: Color) {
    Row(Modifier.padding(top = Spacing.sm), verticalAlignment = Alignment.CenterVertically) {
        Icon(icon, contentDescription = null, tint = color, modifier = Modifier.size(16.dp))
        Spacer(Modifier.width(Spacing.xs))
        Text(text, style = MaterialTheme.typography.bodySmall, color = color, maxLines = 3, overflow = TextOverflow.Ellipsis)
    }
}

@Composable
private fun ModelPicker(selected: String, options: List<String>, onSelect: (String) -> Unit) {
    Column(Modifier.padding(start = Spacing.lg, end = Spacing.lg, top = Spacing.md, bottom = Spacing.lg)) {
        SelectField(label = "Model", value = selected, options = options, onSelect = onSelect)
        Spacer(Modifier.height(Spacing.xs))
        Text(
            "Small is fastest, Large is the most accurate. Testing your key loads every model it can use.",
            style = MaterialTheme.typography.bodySmall,
            color = MusicTheme.colors.textLow,
            modifier = Modifier.padding(start = Spacing.xs),
        )
    }
}

/** Read-only field that opens a dropdown; visually matches [AppTextField]. */
@Composable
private fun SelectField(label: String, value: String, options: List<String>, onSelect: (String) -> Unit) {
    var expanded by remember { mutableStateOf(false) }
    val colors = MusicTheme.colors
    Column {
        Text(label, style = MaterialTheme.typography.labelMedium, color = colors.textMedium, modifier = Modifier.padding(bottom = Spacing.sm, start = Spacing.xs))
        Box {
            Row(
                Modifier
                    .fillMaxWidth()
                    .heightIn(min = 52.dp)
                    .clip(Shapes.input)
                    .background(colors.surfaceRaised)
                    .border(1.dp, if (expanded) colors.accent.copy(alpha = 0.7f) else colors.hairline, Shapes.input)
                    .pressable(onClick = { expanded = true }, pressedScale = 0.99f, onClickLabel = "Change $label")
                    .semantics { contentDescription = "$label: $value" }
                    .padding(horizontal = Spacing.lg),
                verticalAlignment = Alignment.CenterVertically,
            ) {
                Text(value, style = MaterialTheme.typography.bodyLarge, color = colors.textHigh, maxLines = 1, overflow = TextOverflow.Ellipsis, modifier = Modifier.weight(1f))
                Icon(Icons.Rounded.ExpandMore, contentDescription = null, tint = colors.textMedium)
            }
            DropdownMenu(
                expanded = expanded,
                onDismissRequest = { expanded = false },
                containerColor = colors.surfaceRaised,
                shape = Shapes.input,
                modifier = Modifier.heightIn(max = 360.dp),
            ) {
                options.forEach { option ->
                    DropdownMenuItem(
                        text = { Text(option, color = colors.textHigh, maxLines = 1, overflow = TextOverflow.Ellipsis) },
                        trailingIcon = { if (option == value) Icon(Icons.Rounded.Check, contentDescription = "Selected", tint = colors.accentSecondary) },
                        onClick = {
                            expanded = false
                            onSelect(option)
                        },
                    )
                }
            }
        }
    }
}

@Composable
private fun AccentSwatch(option: AccentOption, selected: Boolean, onClick: () -> Unit) {
    val ring by animateColorAsState(if (selected) MusicTheme.colors.textHigh else Color.Transparent, label = "swatchRing")
    Box(
        Modifier
            .size(44.dp)
            .clip(CircleShape)
            .border(2.dp, ring, CircleShape)
            .padding(4.dp)
            .clip(CircleShape)
            .background(androidx.compose.ui.graphics.Brush.linearGradient(listOf(option.primaryFor(MusicTheme.colors.isDark), option.secondaryFor(MusicTheme.colors.isDark))))
            .pressable(onClick = onClick, role = Role.RadioButton, pressedScale = 0.9f)
            .semantics {
                contentDescription = "${option.label} accent"
                this.selected = selected
            },
        contentAlignment = Alignment.Center,
    ) {
        if (selected) Icon(Icons.Rounded.Check, contentDescription = null, tint = MusicTheme.colors.onAccent, modifier = Modifier.size(18.dp))
    }
}

private fun formatBytes(bytes: Long): String = when {
    bytes >= 1L shl 30 -> "%.1f GB".format(bytes / (1L shl 30).toDouble())
    bytes >= 1L shl 20 -> "%.1f MB".format(bytes / (1L shl 20).toDouble())
    bytes >= 1L shl 10 -> "%d KB".format(bytes / (1L shl 10))
    else -> "$bytes B"
}
