package com.crazyman28.musicapp.ui.candidates

import android.Manifest
import android.os.Build
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.Card
import androidx.compose.material3.CardDefaults
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Scaffold
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.material3.TopAppBar
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.core.content.ContextCompat
import androidx.hilt.navigation.compose.hiltViewModel
import com.crazyman28.musicapp.data.model.SongCandidate
import com.crazyman28.musicapp.ui.components.SongThumbnail

@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun CandidatePickerScreen(
    onDownloadStarted: () -> Unit,
    modifier: Modifier = Modifier,
    viewModel: CandidatePickerViewModel = hiltViewModel(),
) {
    val uiState by viewModel.uiState.collectAsState()
    val playlists by viewModel.playlists.collectAsState()
    val context = LocalContext.current

    val notificationPermissionLauncher = rememberLauncherForActivityResult(
        ActivityResultContracts.RequestPermission(),
    ) { /* proceed regardless; download still runs, just without a visible progress notification */ }

    LaunchedEffect(uiState.enqueuedVideoId) {
        if (uiState.enqueuedVideoId != null) onDownloadStarted()
    }

    fun onDownloadTapped(candidate: SongCandidate) {
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU) {
            val granted = ContextCompat.checkSelfPermission(context, Manifest.permission.POST_NOTIFICATIONS)
            if (granted != android.content.pm.PackageManager.PERMISSION_GRANTED) {
                notificationPermissionLauncher.launch(Manifest.permission.POST_NOTIFICATIONS)
            }
        }
        viewModel.requestDownload(candidate)
    }

    Scaffold(
        modifier = modifier,
        topBar = { TopAppBar(title = { Text("Pick the right one") }) },
    ) { padding: PaddingValues ->
        Column(modifier = Modifier.fillMaxSize().padding(padding)) {
            uiState.query?.let { query ->
                Text(
                    text = "Looking for “${query.title}” ${query.artist}".trim(),
                    style = MaterialTheme.typography.titleLarge,
                    modifier = Modifier.padding(16.dp),
                )
            }

            when {
                uiState.isSearching -> Column(
                    modifier = Modifier.fillMaxSize().padding(32.dp),
                    horizontalAlignment = Alignment.CenterHorizontally,
                ) {
                    CircularProgressIndicator()
                    Text("Searching...", modifier = Modifier.padding(top = 12.dp))
                }
                uiState.errorMessage != null -> Text(
                    uiState.errorMessage.orEmpty(),
                    color = MaterialTheme.colorScheme.error,
                    modifier = Modifier.padding(16.dp),
                )
                else -> LazyColumn(
                    contentPadding = PaddingValues(16.dp),
                    verticalArrangement = Arrangement.spacedBy(8.dp),
                ) {
                    items(uiState.candidates) { candidate ->
                        CandidateRow(candidate = candidate, onSelect = { onDownloadTapped(candidate) })
                    }
                }
            }
        }
    }

    uiState.pendingDownload?.let { candidate ->
        AlertDialog(
            onDismissRequest = viewModel::dismissDownloadDialog,
            title = { Text("Add “${candidate.title}” to...") },
            text = {
                Column {
                    TextButton(onClick = { viewModel.confirmDownload(targetPlaylistId = null) }) {
                        Text("Just download it (Library only)")
                    }
                    if (playlists.isNotEmpty()) {
                        playlists.forEach { playlist ->
                            TextButton(onClick = { viewModel.confirmDownload(targetPlaylistId = playlist.id) }) {
                                Text(playlist.name)
                            }
                        }
                    } else {
                        Text(
                            "You don't have any playlists yet - create one from the Library tab first, or just download it.",
                            color = MaterialTheme.colorScheme.onSurfaceVariant,
                            modifier = Modifier.padding(top = 8.dp),
                        )
                    }
                }
            },
            confirmButton = {},
            dismissButton = {
                TextButton(onClick = viewModel::dismissDownloadDialog) { Text("Cancel") }
            },
        )
    }
}

@Composable
private fun CandidateRow(candidate: SongCandidate, onSelect: () -> Unit) {
    Card(
        modifier = Modifier.fillMaxWidth(),
        colors = CardDefaults.cardColors(containerColor = MaterialTheme.colorScheme.surfaceVariant),
    ) {
        Row(
            modifier = Modifier
                .fillMaxWidth()
                .padding(12.dp),
            verticalAlignment = Alignment.CenterVertically,
        ) {
            SongThumbnail(url = candidate.thumbnailUrl)
            Spacer(modifier = Modifier.width(12.dp))
            Column(modifier = Modifier.weight(1f)) {
                Text(candidate.title, maxLines = 2, overflow = TextOverflow.Ellipsis)
                Text(
                    candidate.channelName,
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                    maxLines = 1,
                    overflow = TextOverflow.Ellipsis,
                )
            }
            Spacer(modifier = Modifier.width(8.dp))
            Button(onClick = onSelect) {
                Text("Download")
            }
        }
    }
}
