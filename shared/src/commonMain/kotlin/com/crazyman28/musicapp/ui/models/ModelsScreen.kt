package com.crazyman28.musicapp.ui.models

import androidx.compose.animation.animateContentSize
import androidx.compose.foundation.background
import androidx.compose.foundation.border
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
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.lazy.rememberLazyListState
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.rounded.Check
import androidx.compose.material.icons.rounded.CheckCircle
import androidx.compose.material.icons.rounded.Close
import androidx.compose.material.icons.rounded.Cloud
import androidx.compose.material.icons.rounded.Delete
import androidx.compose.material.icons.rounded.Download
import androidx.compose.material.icons.rounded.ErrorOutline
import androidx.compose.material.icons.rounded.FileOpen
import androidx.compose.material.icons.rounded.Link
import androidx.compose.material.icons.rounded.Memory
import androidx.compose.material.icons.rounded.SdStorage
import androidx.compose.material.icons.rounded.WifiOff
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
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
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.semantics.heading
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import com.crazyman28.musicapp.data.ai.localAiServerSupported
import com.crazyman28.musicapp.data.ai.thisDeviceNoun
import com.crazyman28.musicapp.data.localai.InstalledModel
import com.crazyman28.musicapp.data.localai.LocalModelSpec
import com.crazyman28.musicapp.data.localai.ModelDownload
import com.crazyman28.musicapp.data.localai.ModelRuntime
import com.crazyman28.musicapp.data.localai.formatBytes
import com.crazyman28.musicapp.data.settings.AiEngine
import com.crazyman28.musicapp.ui.common.LocalNotificationPermission
import com.crazyman28.musicapp.ui.common.rememberOpenDocumentPicker
import com.crazyman28.musicapp.ui.components.AppTextField
import com.crazyman28.musicapp.ui.components.ConfirmDialog
import com.crazyman28.musicapp.ui.components.DetailTopBar
import com.crazyman28.musicapp.ui.components.GradientButton
import com.crazyman28.musicapp.ui.components.GradientProgressBar
import com.crazyman28.musicapp.ui.components.InfoBanner
import com.crazyman28.musicapp.ui.components.StatusBadge
import com.crazyman28.musicapp.ui.components.TonalButton
import com.crazyman28.musicapp.ui.components.accentGlow
import com.crazyman28.musicapp.ui.components.pressable
import com.crazyman28.musicapp.ui.playlist.rememberCollapsedFraction
import com.crazyman28.musicapp.ui.shell.LocalBottomChromePadding
import com.crazyman28.musicapp.ui.shell.LocalSnackbarHost
import com.crazyman28.musicapp.ui.theme.EyebrowStyle
import com.crazyman28.musicapp.ui.theme.MusicTheme
import com.crazyman28.musicapp.ui.theme.Shapes
import com.crazyman28.musicapp.ui.theme.Spacing
import org.koin.compose.viewmodel.koinViewModel

/**
 * Download, pick and manage the models that power offline AI discovery: MediaPipe bundles on a
 * phone, GGUF files for the built-in llama.cpp engine on Windows and Linux.
 */
@Composable
fun ModelsScreen(
    onBack: () -> Unit,
    modifier: Modifier = Modifier,
    viewModel: ModelsViewModel = koinViewModel(),
) {
    val installed by viewModel.installed.collectAsStateWithLifecycle()
    val active by viewModel.active.collectAsStateWithLifecycle()
    val engine by viewModel.aiEngine.collectAsStateWithLifecycle()
    val downloads by viewModel.downloads.collectAsStateWithLifecycle()
    val import by viewModel.import.collectAsStateWithLifecycle()
    val storage by viewModel.storage.collectAsStateWithLifecycle()
    val snackbar = LocalSnackbarHost.current
    val notifications = LocalNotificationPermission.current
    val colors = MusicTheme.colors
    val listState = rememberLazyListState()
    val collapsed by rememberCollapsedFraction(listState)

    var confirmDelete by remember { mutableStateOf<InstalledModel?>(null) }
    var showUrlDialog by remember { mutableStateOf(false) }

    LaunchedEffect(viewModel) { viewModel.messages.collect { snackbar.showSnackbar(it) } }

    val importLauncher = rememberOpenDocumentPicker { file ->
        if (file != null) viewModel.importFile(file)
    }

    val installedById = installed.associateBy { it.id }
    val customModels = installed.filter { it.custom }
    // Custom downloads in flight have no catalog card; show them in "Your models".
    val customDownloads = downloads.values.filter { d -> viewModel.catalog.none { it.id == d.id } && d.id !in installedById }

    Box(modifier.fillMaxSize()) {
        LazyColumn(
            state = listState,
            modifier = Modifier.fillMaxSize(),
            contentPadding = PaddingValues(bottom = LocalBottomChromePadding.current + Spacing.xl),
        ) {
            item(key = "hero") { ModelsHero(viewModel.runtime) }

            item(key = "engine") {
                Section(title = "AI engine") {
                    EngineOption(
                        icon = Icons.Rounded.Cloud,
                        title = "Cloud AI",
                        subtitle = if (localAiServerSupported()) {
                            "Uses the AI provider set up in Settings: Mistral, OpenRouter, or Ollama / LM Studio."
                        } else {
                            "Best answers. Needs internet and an API key (Mistral or OpenRouter, set up in Settings)."
                        },
                        selected = engine == AiEngine.CLOUD,
                        onClick = { viewModel.setEngine(AiEngine.CLOUD) },
                    )
                    Hairline()
                    EngineOption(
                        icon = Icons.Rounded.WifiOff,
                        title = "On-device",
                        subtitle = active?.let { "Using ${it.name} · runs on this $thisDeviceNoun, no key needed" } ?: "Download a model below first",
                        selected = engine == AiEngine.ON_DEVICE,
                        onClick = { viewModel.setEngine(AiEngine.ON_DEVICE) },
                    )
                }
            }

            item(key = "note") {
                InfoBanner(
                    text = "The AI runs fully offline. Looking songs up and downloading them still needs internet.",
                    icon = Icons.Rounded.Memory,
                    tint = colors.accentSecondary,
                    modifier = Modifier.padding(horizontal = Spacing.gutter).padding(top = Spacing.lg).widthIn(max = 720.dp),
                )
            }

            item(key = "catalog-title") { SectionTitle("Models") }
            items(viewModel.catalog, key = { "spec-${it.id}" }) { spec ->
                val model = installedById[spec.id]
                CatalogCard(
                    spec = spec,
                    installed = model,
                    isActive = model != null && active?.id == model.id,
                    download = downloads[spec.id],
                    queuedText = viewModel.runtime.queuedText(),
                    lowRam = viewModel.deviceRamGb in 1 until spec.minRamGb,
                    onDownload = {
                        notifications?.requestIfNeeded()
                        viewModel.download(spec)
                    },
                    onCancel = { viewModel.cancel(spec.id) },
                    onDismissError = { viewModel.dismissFailure(spec.id) },
                    onUse = { model?.let(viewModel::use) },
                    onDelete = { confirmDelete = model },
                )
            }

            item(key = "custom-title") { SectionTitle("Your models", "Any ${viewModel.runtime.fileLabel} file") }
            if (customModels.isNotEmpty() || customDownloads.isNotEmpty() || import != null) {
                item(key = "custom") {
                    Section {
                        customModels.forEachIndexed { i, model ->
                            if (i > 0) Hairline()
                            CustomModelRow(
                                model = model,
                                sizeBytes = viewModel.sizeOf(model),
                                isActive = active?.id == model.id,
                                onUse = { viewModel.use(model) },
                                onDelete = { confirmDelete = model },
                            )
                        }
                        customDownloads.forEach { d ->
                            if (customModels.isNotEmpty()) Hairline()
                            PendingRow(
                                name = d.id.substringBeforeLast('.'),
                                download = d,
                                queuedText = viewModel.runtime.queuedText(),
                                onCancel = { viewModel.cancel(d.id) },
                                onDismiss = { viewModel.dismissFailure(d.id) },
                            )
                        }
                        import?.let { imp ->
                            if (customModels.isNotEmpty() || customDownloads.isNotEmpty()) Hairline()
                            PendingRow(
                                name = imp.name,
                                download = ModelDownload.Running(imp.name, imp.bytes, imp.total),
                                verb = "Importing",
                                onCancel = null,
                                onDismiss = {},
                            )
                        }
                    }
                }
            }
            item(key = "custom-actions") {
                Row(
                    Modifier.padding(horizontal = Spacing.gutter).padding(top = Spacing.md).widthIn(max = 720.dp),
                    horizontalArrangement = Arrangement.spacedBy(Spacing.sm),
                ) {
                    TonalButton(
                        text = "Import file",
                        icon = Icons.Rounded.FileOpen,
                        onClick = { importLauncher.launch(listOf("*/*")) },
                        enabled = import == null,
                        modifier = Modifier.weight(1f),
                        contentPadding = PaddingValues(horizontal = Spacing.md, vertical = Spacing.md),
                    )
                    TonalButton(
                        text = "From link",
                        icon = Icons.Rounded.Link,
                        onClick = { showUrlDialog = true },
                        modifier = Modifier.weight(1f),
                        contentPadding = PaddingValues(horizontal = Spacing.md, vertical = Spacing.md),
                    )
                }
            }

            item(key = "storage") {
                Row(
                    Modifier.padding(horizontal = Spacing.gutter).padding(top = Spacing.xl).widthIn(max = 720.dp),
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    Icon(Icons.Rounded.SdStorage, contentDescription = null, tint = colors.textLow, modifier = Modifier.size(16.dp))
                    Spacer(Modifier.width(Spacing.sm))
                    Text(
                        "Models use ${formatBytes(storage.usedBytes)} · ${formatBytes(storage.freeBytes)} free" +
                            if (viewModel.deviceRamGb > 0) " · ${viewModel.deviceRamGb} GB RAM" else "",
                        style = MaterialTheme.typography.bodySmall,
                        color = colors.textLow,
                    )
                }
            }
        }
        DetailTopBar(title = "On-device AI", collapsedFraction = collapsed, onBack = onBack)
    }

    confirmDelete?.let { model ->
        ConfirmDialog(
            title = "Delete ${model.name}?",
            message = "Frees ${formatBytes(viewModel.sizeOf(model))}. You can download it again any time.",
            confirmLabel = "Delete",
            onConfirm = { viewModel.delete(model); confirmDelete = null },
            onDismiss = { confirmDelete = null },
        )
    }
    if (showUrlDialog) {
        UrlDialog(
            runtime = viewModel.runtime,
            onConfirm = { url -> showUrlDialog = false; notifications?.requestIfNeeded(); viewModel.downloadFromUrl(url) },
            onDismiss = { showUrlDialog = false },
        )
    }
}

private fun ModelRuntime.queuedText(): String = when (this) {
    ModelRuntime.MEDIAPIPE -> "Waiting for network…"
    ModelRuntime.LLAMA_CPP -> "Starting…"
}

@Composable
private fun ModelsHero(runtime: ModelRuntime) {
    val colors = MusicTheme.colors
    Column(
        Modifier
            .fillMaxWidth()
            .accentGlow(colors.accentGlow.copy(alpha = 0.4f), centerFraction = Offset(0.85f, 0.1f), radiusFraction = 0.9f)
            .statusBarsPadding()
            .padding(top = 56.dp)
            .padding(horizontal = Spacing.gutter, vertical = Spacing.sm),
    ) {
        Box(Modifier.size(44.dp).clip(Shapes.input).background(colors.accentGradient), contentAlignment = Alignment.Center) {
            Icon(Icons.Rounded.Memory, contentDescription = null, tint = colors.onAccent, modifier = Modifier.size(24.dp))
        }
        Spacer(Modifier.height(Spacing.md))
        Text("On-device AI", style = MaterialTheme.typography.displaySmall, color = colors.textHigh, modifier = Modifier.semantics { heading() })
        Spacer(Modifier.height(Spacing.xs))
        Text(
            when (runtime) {
                ModelRuntime.MEDIAPIPE -> "Run AI discovery right on your phone - offline, private, and free. Download a model once to get started."
                ModelRuntime.LLAMA_CPP -> "Run AI discovery right on this computer - offline, private, and free. Download a model once; " +
                    "it runs on the processor, no graphics card or other app needed."
            },
            style = MaterialTheme.typography.bodyMedium,
            color = colors.textMedium,
        )
    }
}

@Composable
private fun SectionTitle(title: String, subtitle: String? = null) {
    val colors = MusicTheme.colors
    Column(Modifier.padding(horizontal = Spacing.gutter).padding(top = Spacing.xl, bottom = Spacing.sm).padding(start = Spacing.xs)) {
        Text(title.uppercase(), style = EyebrowStyle, color = colors.textLow, modifier = Modifier.semantics { heading() })
        subtitle?.let { Text(it, style = MaterialTheme.typography.bodySmall, color = colors.textLow) }
    }
}

@Composable
private fun Section(title: String? = null, content: @Composable () -> Unit) {
    val colors = MusicTheme.colors
    Column(Modifier.fillMaxWidth()) {
        title?.let { SectionTitle(it) }
        Column(
            Modifier
                .padding(horizontal = Spacing.gutter)
                .widthIn(max = 720.dp)
                .fillMaxWidth()
                .clip(Shapes.card)
                .background(colors.surface),
        ) { content() }
    }
}

@Composable
private fun Hairline() {
    Box(Modifier.padding(start = 64.dp).fillMaxWidth().height(1.dp).background(MusicTheme.colors.hairline))
}

@Composable
private fun EngineOption(icon: ImageVector, title: String, subtitle: String, selected: Boolean, onClick: () -> Unit) {
    val colors = MusicTheme.colors
    Row(
        Modifier
            .fillMaxWidth()
            .heightIn(min = 64.dp)
            .pressable(onClick = onClick, pressedScale = 0.99f, role = androidx.compose.ui.semantics.Role.RadioButton)
            .padding(horizontal = Spacing.lg, vertical = Spacing.md),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Box(Modifier.size(36.dp).clip(Shapes.input).background(colors.accentSecondary.copy(alpha = 0.12f)), contentAlignment = Alignment.Center) {
            Icon(icon, contentDescription = null, tint = colors.accentSecondary, modifier = Modifier.size(20.dp))
        }
        Spacer(Modifier.width(Spacing.md))
        Column(Modifier.weight(1f)) {
            Text(title, style = MaterialTheme.typography.titleSmall, color = colors.textHigh)
            Text(subtitle, style = MaterialTheme.typography.bodySmall, color = colors.textMedium, maxLines = 2, overflow = TextOverflow.Ellipsis)
        }
        Spacer(Modifier.width(Spacing.sm))
        RadioDot(selected)
    }
}

@Composable
private fun RadioDot(selected: Boolean) {
    val colors = MusicTheme.colors
    Box(
        Modifier
            .size(22.dp)
            .clip(Shapes.pill)
            .then(if (selected) Modifier.background(colors.accent) else Modifier.border(2.dp, colors.textLow, Shapes.pill)),
        contentAlignment = Alignment.Center,
    ) {
        if (selected) Icon(Icons.Rounded.Check, contentDescription = null, tint = colors.onAccent, modifier = Modifier.size(14.dp))
    }
}

@Composable
private fun CatalogCard(
    spec: LocalModelSpec,
    installed: InstalledModel?,
    isActive: Boolean,
    download: ModelDownload?,
    queuedText: String,
    lowRam: Boolean,
    onDownload: () -> Unit,
    onCancel: () -> Unit,
    onDismissError: () -> Unit,
    onUse: () -> Unit,
    onDelete: () -> Unit,
) {
    val colors = MusicTheme.colors
    Column(
        Modifier
            .padding(horizontal = Spacing.gutter, vertical = Spacing.xs + Spacing.xxs)
            .widthIn(max = 720.dp)
            .fillMaxWidth()
            .clip(Shapes.card)
            .background(colors.surface)
            .then(if (isActive) Modifier.border(1.5.dp, colors.accent.copy(alpha = 0.7f), Shapes.card) else Modifier)
            .animateContentSize()
            .padding(Spacing.lg),
    ) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            Text(
                spec.name,
                style = MaterialTheme.typography.titleMedium,
                color = colors.textHigh,
                maxLines = 1,
                overflow = TextOverflow.Ellipsis,
                modifier = Modifier.weight(1f, fill = false),
            )
            Spacer(Modifier.width(Spacing.sm))
            when {
                isActive -> StatusBadge("In use", colors.success, icon = Icons.Rounded.CheckCircle)
                spec.recommended -> StatusBadge("Recommended", colors.accentSecondary)
            }
        }
        Spacer(Modifier.height(Spacing.xs))
        Text(spec.tagline, style = MaterialTheme.typography.bodyMedium, color = colors.textMedium)
        Spacer(Modifier.height(Spacing.sm))
        Text(
            "${formatBytes(spec.sizeBytes)} · ${spec.minRamGb}+ GB RAM · ${spec.license}",
            style = MaterialTheme.typography.labelMedium,
            color = if (lowRam) colors.warning else colors.textLow,
        )
        if (lowRam && installed == null) {
            Text("May be too big for this $thisDeviceNoun", style = MaterialTheme.typography.labelMedium, color = colors.warning)
        }
        Spacer(Modifier.height(Spacing.md))

        when {
            installed != null -> Row(verticalAlignment = Alignment.CenterVertically) {
                if (isActive) {
                    Text("Ready · runs offline", style = MaterialTheme.typography.labelLarge, color = colors.success, modifier = Modifier.weight(1f))
                } else {
                    GradientButton(text = "Use this model", onClick = onUse, contentPadding = PaddingValues(horizontal = Spacing.lg, vertical = Spacing.sm))
                    Spacer(Modifier.weight(1f))
                }
                TonalButton(
                    text = "Delete",
                    icon = Icons.Rounded.Delete,
                    onClick = onDelete,
                    content = colors.textMedium,
                    contentPadding = PaddingValues(horizontal = Spacing.md, vertical = Spacing.sm),
                )
            }
            download is ModelDownload.Running || download is ModelDownload.Queued -> DownloadProgress(download, onCancel, verb = "Downloading", queuedText = queuedText)
            download is ModelDownload.Failed -> Column {
                Row(verticalAlignment = Alignment.Top) {
                    Icon(Icons.Rounded.ErrorOutline, contentDescription = null, tint = colors.danger, modifier = Modifier.size(18.dp))
                    Spacer(Modifier.width(Spacing.sm))
                    Text(download.message, style = MaterialTheme.typography.bodySmall, color = colors.danger)
                }
                Spacer(Modifier.height(Spacing.sm))
                Row(horizontalArrangement = Arrangement.spacedBy(Spacing.sm)) {
                    GradientButton(text = "Try again", onClick = onDownload, contentPadding = PaddingValues(horizontal = Spacing.lg, vertical = Spacing.sm))
                    TonalButton(text = "Dismiss", onClick = onDismissError, contentPadding = PaddingValues(horizontal = Spacing.lg, vertical = Spacing.sm))
                }
            }
            else -> GradientButton(
                text = "Download · ${formatBytes(spec.sizeBytes)}",
                icon = Icons.Rounded.Download,
                onClick = onDownload,
                contentPadding = PaddingValues(horizontal = Spacing.lg, vertical = Spacing.sm),
            )
        }
    }
}

@Composable
private fun DownloadProgress(download: ModelDownload, onCancel: (() -> Unit)?, verb: String, queuedText: String) {
    val colors = MusicTheme.colors
    val running = download as? ModelDownload.Running
    Column {
        Row(verticalAlignment = Alignment.CenterVertically) {
            Text(
                when {
                    running == null -> queuedText
                    running.total > 0 -> "$verb · ${formatBytes(running.bytes)} of ${formatBytes(running.total)}"
                    running.bytes > 0 -> "$verb · ${formatBytes(running.bytes)}"
                    else -> "Starting…"
                },
                style = MaterialTheme.typography.labelLarge,
                color = colors.textMedium,
                maxLines = 1,
                overflow = TextOverflow.Ellipsis,
                modifier = Modifier.weight(1f),
            )
            running?.fraction?.let {
                Text("${(it * 100).toInt()}%", style = MaterialTheme.typography.labelLarge, color = colors.textHigh)
            }
            if (onCancel != null) {
                Spacer(Modifier.width(Spacing.xs))
                Box(
                    Modifier.size(36.dp).clip(Shapes.pill).pressable(onClick = onCancel, onClickLabel = "Cancel download"),
                    contentAlignment = Alignment.Center,
                ) {
                    Icon(Icons.Rounded.Close, contentDescription = "Cancel download", tint = colors.textMedium, modifier = Modifier.size(20.dp))
                }
            }
        }
        Spacer(Modifier.height(Spacing.sm))
        GradientProgressBar(progress = running?.fraction, modifier = Modifier.fillMaxWidth())
    }
}

@Composable
private fun CustomModelRow(model: InstalledModel, sizeBytes: Long, isActive: Boolean, onUse: () -> Unit, onDelete: () -> Unit) {
    val colors = MusicTheme.colors
    Row(
        Modifier
            .fillMaxWidth()
            .heightIn(min = 64.dp)
            .pressable(onClick = onUse, pressedScale = 0.99f, onClickLabel = "Use this model")
            .padding(start = Spacing.lg, end = Spacing.xs, top = Spacing.md, bottom = Spacing.md),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Box(Modifier.size(36.dp).clip(Shapes.input).background(colors.accentSecondary.copy(alpha = 0.12f)), contentAlignment = Alignment.Center) {
            Icon(Icons.Rounded.Memory, contentDescription = null, tint = colors.accentSecondary, modifier = Modifier.size(20.dp))
        }
        Spacer(Modifier.width(Spacing.md))
        Column(Modifier.weight(1f)) {
            Text(model.name, style = MaterialTheme.typography.titleSmall, color = colors.textHigh, maxLines = 1, overflow = TextOverflow.Ellipsis)
            Text(
                if (isActive) "In use · ${formatBytes(sizeBytes)}" else formatBytes(sizeBytes),
                style = MaterialTheme.typography.bodySmall,
                color = if (isActive) colors.success else colors.textMedium,
            )
        }
        RadioDot(isActive)
        Box(
            Modifier.size(44.dp).clip(Shapes.pill).pressable(onClick = onDelete, onClickLabel = "Delete ${model.name}"),
            contentAlignment = Alignment.Center,
        ) {
            Icon(Icons.Rounded.Delete, contentDescription = "Delete ${model.name}", tint = colors.textLow, modifier = Modifier.size(20.dp))
        }
    }
}

@Composable
private fun PendingRow(
    name: String,
    download: ModelDownload,
    verb: String = "Downloading",
    queuedText: String = "Starting…",
    onCancel: (() -> Unit)?,
    onDismiss: () -> Unit,
) {
    val colors = MusicTheme.colors
    Column(Modifier.fillMaxWidth().padding(horizontal = Spacing.lg, vertical = Spacing.md)) {
        Text(name, style = MaterialTheme.typography.titleSmall, color = colors.textHigh, maxLines = 1, overflow = TextOverflow.Ellipsis)
        Spacer(Modifier.height(Spacing.xs))
        if (download is ModelDownload.Failed) {
            Row(verticalAlignment = Alignment.CenterVertically) {
                Text(download.message, style = MaterialTheme.typography.bodySmall, color = colors.danger, modifier = Modifier.weight(1f))
                TextButton(onClick = onDismiss) { Text("Dismiss") }
            }
        } else {
            DownloadProgress(download, onCancel, verb, queuedText)
        }
    }
}

@Composable
private fun UrlDialog(runtime: ModelRuntime, onConfirm: (String) -> Unit, onDismiss: () -> Unit) {
    val colors = MusicTheme.colors
    var url by remember { mutableStateOf("") }
    AlertDialog(
        onDismissRequest = onDismiss,
        containerColor = colors.surface,
        title = { Text("Download from link", color = colors.textHigh) },
        text = {
            Column {
                Text(
                    when (runtime) {
                        ModelRuntime.MEDIAPIPE -> "Paste a direct link to a MediaPipe model (.task or .litertlm), e.g. from huggingface.co/litert-community."
                        ModelRuntime.LLAMA_CPP -> "Paste a direct link to a GGUF model (.gguf), e.g. a Q4_K_M file from huggingface.co."
                    },
                    style = MaterialTheme.typography.bodyMedium,
                    color = colors.textMedium,
                )
                Spacer(Modifier.height(Spacing.md))
                AppTextField(value = url, onValueChange = { url = it }, placeholder = "https://…", onImeAction = { if (url.isNotBlank()) onConfirm(url) })
            }
        },
        confirmButton = { TextButton(onClick = { onConfirm(url) }, enabled = url.isNotBlank()) { Text("Download") } },
        dismissButton = { TextButton(onClick = onDismiss) { Text("Cancel") } },
    )
}
