package com.crazyman28.musicapp.ui.candidates

import android.Manifest
import android.os.Build
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.material3.Card
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.Scaffold
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.material3.TopAppBar
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.unit.dp
import androidx.core.content.ContextCompat
import androidx.hilt.navigation.compose.hiltViewModel
import com.crazyman28.musicapp.data.model.SongCandidate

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

    fun requestDownload(candidate: SongCandidate) {
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU) {
            val granted = ContextCompat.checkSelfPermission(context, Manifest.permission.POST_NOTIFICATIONS)
            if (granted != android.content.pm.PackageManager.PERMISSION_GRANTED) {
                notificationPermissionLauncher.launch(Manifest.permission.POST_NOTIFICATIONS)
            }
        }
        viewModel.confirmDownload(candidate, targetPlaylistId = playlists.firstOrNull()?.id)
    }

    Scaffold(
        modifier = modifier,
        topBar = { TopAppBar(title = { Text("Pick the right one") }) },
    ) { padding: PaddingValues ->
        Column(modifier = Modifier.fillMaxSize().padding(padding)) {
            uiState.query?.let { query ->
                Text(
                    text = "Looking for \"${query.title}\" ${query.artist}".trim(),
                    modifier = Modifier.padding(16.dp),
                )
            }

            when {
                uiState.isSearching -> CircularProgressIndicator(modifier = Modifier.padding(16.dp))
                uiState.errorMessage != null -> Text(uiState.errorMessage.orEmpty(), modifier = Modifier.padding(16.dp))
                else -> LazyColumn(
                    contentPadding = PaddingValues(16.dp),
                    verticalArrangement = Arrangement.spacedBy(8.dp),
                ) {
                    items(uiState.candidates) { candidate ->
                        CandidateRow(candidate = candidate, onSelect = { requestDownload(candidate) })
                    }
                }
            }
        }
    }
}

@Composable
private fun CandidateRow(candidate: SongCandidate, onSelect: () -> Unit) {
    Card(modifier = Modifier.fillMaxWidth()) {
        Row(
            modifier = Modifier
                .fillMaxWidth()
                .padding(12.dp),
            horizontalArrangement = Arrangement.SpaceBetween,
        ) {
            Column {
                Text(candidate.title)
                Text(candidate.channelName)
            }
            TextButton(onClick = onSelect) {
                Text("Download")
            }
        }
    }
}
