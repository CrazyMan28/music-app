package com.crazyman28.musicapp

import android.os.Bundle
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.AutoAwesome
import androidx.compose.material.icons.filled.LibraryMusic
import androidx.compose.material.icons.filled.Settings
import androidx.compose.material3.Icon
import androidx.compose.material3.NavigationBar
import androidx.compose.material3.NavigationBarItem
import androidx.compose.material3.Scaffold
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.ui.Modifier
import androidx.navigation.NavDestination.Companion.hierarchy
import androidx.navigation.NavGraph.Companion.findStartDestination
import androidx.navigation.compose.currentBackStackEntryAsState
import androidx.navigation.compose.rememberNavController
import com.crazyman28.musicapp.ui.navigation.Destination
import com.crazyman28.musicapp.ui.navigation.MusicAppNavGraph
import com.crazyman28.musicapp.ui.nowplaying.NowPlayingBar
import com.crazyman28.musicapp.ui.theme.MusicAppTheme
import dagger.hilt.android.AndroidEntryPoint

private data class BottomNavItem(val destination: Destination, val label: String, val icon: androidx.compose.ui.graphics.vector.ImageVector)

private val bottomNavItems = listOf(
    BottomNavItem(Destination.Library, "Library", Icons.Default.LibraryMusic),
    BottomNavItem(Destination.Ask, "Ask AI", Icons.Default.AutoAwesome),
    BottomNavItem(Destination.Settings, "Settings", Icons.Default.Settings),
)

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
    val backStackEntry by navController.currentBackStackEntryAsState()
    val currentRoute = backStackEntry?.destination

    val showBottomChrome = bottomNavItems.any { item ->
        currentRoute?.hierarchy?.any { it.route == item.destination.route } == true
    }

    Scaffold(
        bottomBar = {
            if (showBottomChrome) {
                Column {
                    NowPlayingBar(navController = navController)
                    NavigationBar {
                        bottomNavItems.forEach { item ->
                            val selected = currentRoute?.hierarchy?.any { it.route == item.destination.route } == true
                            NavigationBarItem(
                                selected = selected,
                                onClick = {
                                    navController.navigate(item.destination.route) {
                                        popUpTo(navController.graph.findStartDestination().id) { saveState = true }
                                        launchSingleTop = true
                                        restoreState = true
                                    }
                                },
                                icon = { Icon(item.icon, contentDescription = item.label) },
                                label = { Text(item.label) },
                            )
                        }
                    }
                }
            }
        },
    ) { innerPadding ->
        Box(modifier = Modifier.fillMaxSize()) {
            MusicAppNavGraph(navController = navController, innerPadding = innerPadding)
        }
    }
}
