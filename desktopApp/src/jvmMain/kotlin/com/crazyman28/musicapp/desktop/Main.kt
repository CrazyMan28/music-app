package com.crazyman28.musicapp.desktop

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.material3.Button
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.unit.dp
import androidx.compose.ui.window.Window
import androidx.compose.ui.window.application

fun main() = application {
    Window(
        onCloseRequest = ::exitApplication,
        title = "Music App",
    ) {
        MaterialTheme {
            Surface(modifier = Modifier.fillMaxSize()) {
                MusicAppDesktop()
            }
        }
    }
}

@Composable
private fun MusicAppDesktop() {
    var state by remember { mutableStateOf(DesktopSearchState()) }

    Column(
        modifier = Modifier
            .fillMaxSize()
            .padding(32.dp),
        verticalArrangement = Arrangement.spacedBy(16.dp),
    ) {
        Text("Music App", style = MaterialTheme.typography.headlineLarge)
        Text(
            "Windows desktop edition",
            style = MaterialTheme.typography.titleMedium,
        )
        Text("Describe a song to begin a search.")

        Spacer(modifier = Modifier.height(8.dp))

        Row(modifier = Modifier.fillMaxWidth()) {
            OutlinedTextField(
                value = state.query,
                onValueChange = { state = state.copy(query = it, validationMessage = null) },
                modifier = Modifier.weight(1f),
                label = { Text("Song or artist") },
                singleLine = true,
                isError = state.validationMessage != null,
            )
            Spacer(modifier = Modifier.width(12.dp))
            Button(onClick = { state = state.submit(state.query) }) {
                Text("Search")
            }
        }

        state.validationMessage?.let { message ->
            Text(message, color = MaterialTheme.colorScheme.error)
        }

        state.submittedQuery?.let { submittedQuery ->
            Text("Searching for: $submittedQuery")
        }
    }
}
