package com.crazyman28.musicapp

import android.os.Bundle
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.material3.Scaffold
import androidx.compose.runtime.Composable
import androidx.compose.ui.Modifier
import androidx.navigation.compose.rememberNavController
import com.crazyman28.musicapp.ui.navigation.MusicAppNavGraph
import com.crazyman28.musicapp.ui.nowplaying.NowPlayingBar
import com.crazyman28.musicapp.ui.theme.MusicAppTheme
import dagger.hilt.android.AndroidEntryPoint

@AndroidEntryPoint
class MainActivity : ComponentActivity() {
    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        enableEdgeToEdge()
        setContent {
            MusicAppTheme {
                MusicAppRoot()
            }
        }
    }
}

@Composable
private fun MusicAppRoot() {
    val navController = rememberNavController()
    Scaffold(
        bottomBar = { NowPlayingBar(navController = navController) },
    ) { innerPadding ->
        Box(modifier = Modifier.fillMaxSize()) {
            MusicAppNavGraph(navController = navController, innerPadding = innerPadding)
        }
    }
}
