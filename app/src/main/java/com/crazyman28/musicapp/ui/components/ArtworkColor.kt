package com.crazyman28.musicapp.ui.components

import android.graphics.Bitmap
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.MutableState
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.platform.LocalContext
import androidx.core.graphics.ColorUtils
import androidx.core.graphics.scale
import coil3.SingletonImageLoader
import coil3.request.ImageRequest
import coil3.request.SuccessResult
import coil3.request.allowHardware
import coil3.toBitmap
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext

private val colorCache = HashMap<String, Color>()

/**
 * Returns a vivid, dark-UI-safe color sampled from the artwork at [url] (or [fallback] until it's
 * ready). Uses a tiny downscaled bitmap and picks the most saturated well-populated hue bucket -
 * a dependency-free stand-in for androidx.palette's "vibrant" swatch.
 */
@Composable
fun rememberArtworkColor(url: String?, fallback: Color): Color {
    val context = LocalContext.current
    val state: MutableState<Color> = remember(url) { mutableStateOf(url?.let { colorCache[it] } ?: fallback) }
    LaunchedEffect(url) {
        if (url.isNullOrBlank()) {
            state.value = fallback
            return@LaunchedEffect
        }
        colorCache[url]?.let { state.value = it; return@LaunchedEffect }
        val loader = SingletonImageLoader.get(context)
        val request = ImageRequest.Builder(context)
            .data(url)
            .allowHardware(false)
            .size(64, 64)
            .build()
        val result = runCatching { loader.execute(request) }.getOrNull()
        val bitmap = (result as? SuccessResult)?.image?.toBitmap() ?: return@LaunchedEffect
        val color = withContext(Dispatchers.Default) { extractVibrant(bitmap) } ?: return@LaunchedEffect
        colorCache[url] = color
        state.value = color
    }
    return state.value
}

private fun extractVibrant(source: Bitmap): Color? {
    val bmp = if (source.width > 32 || source.height > 32) source.scale(32, 32) else source
    val buckets = FloatArray(12) // weighted saturation per 30deg hue bucket
    val sums = Array(12) { FloatArray(3) }
    val hsl = FloatArray(3)
    for (y in 0 until bmp.height) {
        for (x in 0 until bmp.width) {
            val pixel = bmp.getPixel(x, y)
            ColorUtils.colorToHSL(pixel, hsl)
            val (h, s, l) = Triple(hsl[0], hsl[1], hsl[2])
            if (l < 0.12f || l > 0.9f || s < 0.2f) continue
            val bucket = ((h / 30f).toInt()).coerceIn(0, 11)
            val weight = s * (1f - kotlin.math.abs(l - 0.5f))
            buckets[bucket] += weight
            sums[bucket][0] += h * weight
            sums[bucket][1] += s * weight
            sums[bucket][2] += l * weight
        }
    }
    val best = buckets.indices.maxByOrNull { buckets[it] } ?: return null
    val w = buckets[best]
    if (w <= 0f) return null
    val h = sums[best][0] / w
    // Clamp into a range that reads well as a glow on near-black.
    val s = (sums[best][1] / w).coerceIn(0.45f, 0.85f)
    val l = (sums[best][2] / w).coerceIn(0.42f, 0.58f)
    return Color(ColorUtils.HSLToColor(floatArrayOf(h, s, l)))
}
