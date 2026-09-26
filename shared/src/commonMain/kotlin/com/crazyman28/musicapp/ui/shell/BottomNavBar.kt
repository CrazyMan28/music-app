package com.crazyman28.musicapp.ui.shell

import androidx.compose.animation.animateColorAsState
import androidx.compose.animation.core.animateDpAsState
import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.animation.core.tween
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.navigationBarsPadding
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.outlined.AutoAwesome
import androidx.compose.material.icons.outlined.LibraryMusic
import androidx.compose.material.icons.outlined.Search
import androidx.compose.material.icons.outlined.Settings
import androidx.compose.material.icons.rounded.AutoAwesome
import androidx.compose.material.icons.rounded.LibraryMusic
import androidx.compose.material.icons.rounded.Search
import androidx.compose.material.icons.rounded.Settings
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.selected
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import com.crazyman28.musicapp.ui.components.pressable
import com.crazyman28.musicapp.ui.navigation.Destination
import com.crazyman28.musicapp.ui.theme.MusicTheme
import com.crazyman28.musicapp.ui.theme.Shapes
import com.crazyman28.musicapp.ui.theme.Sizes

data class TopLevelTab(
    val route: String,
    val baseRoute: String,
    val label: String,
    val icon: ImageVector,
    val selectedIcon: ImageVector,
)

val TopLevelTabs = listOf(
    TopLevelTab(Destination.Library.route, Destination.Library.route, "Library", Icons.Outlined.LibraryMusic, Icons.Rounded.LibraryMusic),
    TopLevelTab(Destination.Search.route, Destination.Search.BASE, "Search", Icons.Outlined.Search, Icons.Rounded.Search),
    TopLevelTab(Destination.AiChatList.route, Destination.AiChatList.route, "AI", Icons.Outlined.AutoAwesome, Icons.Rounded.AutoAwesome),
    TopLevelTab(Destination.Settings.route, Destination.Settings.route, "Settings", Icons.Outlined.Settings, Icons.Rounded.Settings),
)

/**
 * Compact custom navigation bar. Sits on a gradient scrim (content fades out underneath rather
 * than hitting a hard edge); the selected tab gets an animated accent pill behind a filled icon.
 */
@Composable
fun BottomNavBar(
    selectedRoute: String?,
    onSelect: (TopLevelTab) -> Unit,
    modifier: Modifier = Modifier,
) {
    val colors = MusicTheme.colors
    Column(modifier.fillMaxWidth()) {
        Box(Modifier.fillMaxWidth().height(12.dp).background(Brush.verticalGradient(listOf(Color.Transparent, colors.background))))
        Column(Modifier.fillMaxWidth().background(colors.background).navigationBarsPadding()) {
        Row(
            Modifier.fillMaxWidth().height(Sizes.navBarHeight).padding(horizontal = 8.dp),
            verticalAlignment = Alignment.CenterVertically,
        ) {
            TopLevelTabs.forEach { tab ->
                NavItem(
                    tab = tab,
                    selected = selectedRoute == tab.route,
                    onClick = { onSelect(tab) },
                    modifier = Modifier.weight(1f),
                )
            }
        }
        }
    }
}

@Composable
private fun NavItem(tab: TopLevelTab, selected: Boolean, onClick: () -> Unit, modifier: Modifier) {
    val colors = MusicTheme.colors
    val pillWidth by animateDpAsState(if (selected) 56.dp else 24.dp, tween(260), label = "pillW")
    val pillAlpha by animateFloatAsState(if (selected) 1f else 0f, tween(200), label = "pillA")
    val iconTint by animateColorAsState(if (selected) colors.textHigh else colors.textLow, tween(200), label = "navIcon")
    val labelColor by animateColorAsState(if (selected) colors.textHigh else colors.textLow, tween(200), label = "navLabel")
    Column(
        modifier
            .clip(Shapes.card)
            .pressable(onClick = onClick, role = Role.Tab, pressedScale = 0.92f, showRipple = false)
            .semantics { this.selected = selected }
            .padding(vertical = 6.dp),
        horizontalAlignment = Alignment.CenterHorizontally,
        verticalArrangement = Arrangement.Center,
    ) {
        Box(contentAlignment = Alignment.Center, modifier = Modifier.height(30.dp).width(56.dp)) {
            Box(
                Modifier
                    .width(pillWidth)
                    .height(30.dp)
                    .graphicsLayer { alpha = pillAlpha }
                    .clip(Shapes.pill)
                    .background(Brush.horizontalGradient(listOf(colors.accent.copy(alpha = 0.35f), colors.accentSecondary.copy(alpha = 0.25f)))),
            )
            Icon(
                if (selected) tab.selectedIcon else tab.icon,
                contentDescription = null,
                tint = iconTint,
                modifier = Modifier.size(Sizes.icon),
            )
        }
        Spacer(Modifier.height(4.dp))
        Text(
            tab.label,
            style = MaterialTheme.typography.labelSmall,
            fontWeight = if (selected) FontWeight.Bold else FontWeight.Medium,
            color = labelColor,
            maxLines = 1,
        )
    }
}
