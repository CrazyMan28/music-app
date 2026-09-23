package com.crazyman28.musicapp.ui.components

import androidx.compose.runtime.Composable
import androidx.compose.ui.graphics.Color

/**
 * Returns a vivid, dark-UI-safe color sampled from the artwork at [url] (or [fallback] until it's
 * ready). Implementation lives in jvmCommonMain (it fetches over Ktor and samples pixels) - a
 * dependency-free stand-in for androidx.palette's "vibrant" swatch.
 */
@Composable
expect fun rememberArtworkColor(url: String?, fallback: Color): Color
