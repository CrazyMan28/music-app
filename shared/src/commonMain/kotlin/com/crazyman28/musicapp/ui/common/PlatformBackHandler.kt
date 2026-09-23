package com.crazyman28.musicapp.ui.common

import androidx.compose.runtime.Composable

/** Android: intercepts the system back gesture/button. Desktop: no-op (no system back gesture;
 * the screen's own collapse/close controls handle this there). */
@Composable
expect fun PlatformBackHandler(enabled: Boolean = true, onBack: () -> Unit)
