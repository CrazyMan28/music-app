package com.crazyman28.musicapp.ui.ask

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Send
import androidx.compose.material.icons.filled.Settings
import androidx.compose.material3.Button
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Scaffold
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.material3.TopAppBar
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.unit.dp
import androidx.hilt.navigation.compose.hiltViewModel

@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun AskScreen(
    onCandidatesReady: () -> Unit,
    onOpenSettings: () -> Unit,
    modifier: Modifier = Modifier,
    viewModel: AskViewModel = hiltViewModel(),
) {
    val uiState by viewModel.uiState.collectAsState()
    var manualMode by remember { mutableStateOf(false) }
    var manualTitle by remember { mutableStateOf("") }
    var manualArtist by remember { mutableStateOf("") }

    LaunchedEffect(Unit) { viewModel.refreshKeyState() }

    Scaffold(
        modifier = modifier,
        topBar = {
            TopAppBar(
                title = { Text("Ask for a song") },
                actions = {
                    IconButton(onClick = onOpenSettings) {
                        Icon(Icons.Default.Settings, contentDescription = "Settings")
                    }
                },
            )
        },
    ) { padding: PaddingValues ->
        Column(
            modifier = Modifier
                .fillMaxSize()
                .padding(padding)
                .padding(16.dp),
            verticalArrangement = Arrangement.spacedBy(12.dp),
        ) {
            if (uiState.missingMistralKey) {
                Text("Set your Mistral API key in Settings to use AI song search.")
            }

            if (!manualMode) {
                OutlinedTextField(
                    value = uiState.inputText,
                    onValueChange = viewModel::onInputChanged,
                    label = { Text("Describe the song you want") },
                    placeholder = { Text("e.g. Blinding Lights by The Weeknd") },
                    modifier = Modifier.fillMaxWidth(),
                )

                Button(
                    onClick = { viewModel.submit(onCandidatesReady) },
                    enabled = !uiState.isLoading && uiState.inputText.isNotBlank(),
                    modifier = Modifier.fillMaxWidth(),
                ) {
                    if (uiState.isLoading) {
                        CircularProgressIndicator(modifier = Modifier.padding(end = 8.dp))
                    } else {
                        Icon(Icons.Default.Send, contentDescription = null)
                    }
                    Text("  Find it")
                }

                uiState.errorMessage?.let { Text(it) }

                TextButton(onClick = { manualMode = true }) {
                    Text("Skip AI - I'll type the title/artist myself")
                }
            } else {
                OutlinedTextField(
                    value = manualTitle,
                    onValueChange = { manualTitle = it },
                    label = { Text("Song title") },
                    modifier = Modifier.fillMaxWidth(),
                )
                OutlinedTextField(
                    value = manualArtist,
                    onValueChange = { manualArtist = it },
                    label = { Text("Artist (optional)") },
                    modifier = Modifier.fillMaxWidth(),
                )
                Button(
                    onClick = { viewModel.submitManual(manualTitle, manualArtist, onCandidatesReady) },
                    enabled = manualTitle.isNotBlank(),
                    modifier = Modifier.fillMaxWidth(),
                ) {
                    Text("Search")
                }
                TextButton(onClick = { manualMode = false }) {
                    Text("Use AI instead")
                }
            }
        }
    }
}
