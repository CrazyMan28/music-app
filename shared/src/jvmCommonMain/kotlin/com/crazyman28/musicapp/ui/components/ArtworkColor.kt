package com.crazyman28.musicapp.ui.components

import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.MutableState
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.ImageBitmap
import androidx.compose.ui.graphics.toPixelMap
import com.crazyman28.musicapp.data.network.AppKtorClient
import io.ktor.client.call.body
import io.ktor.client.request.get
import io.ktor.client.statement.HttpResponse
import io.ktor.http.isSuccess
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext

private val colorCache = HashMap<String, Color>()

@Composable
actual fun rememberArtworkColor(url: String?, fallback: Color): Color {
    val state: MutableState<Color> = remember(url) { mutableStateOf(url?.let { colorCache[it] } ?: fallback) }
    LaunchedEffect(url) {
        if (url.isNullOrBlank()) {
            state.value = fallback
            return@LaunchedEffect
        }
        colorCache[url]?.let { state.value = it; return@LaunchedEffect }
        val bitmap = withContext(Dispatchers.Default) { fetchImageBitmap(url) } ?: return@LaunchedEffect
        val color = withContext(Dispatchers.Default) { extractVibrant(bitmap) } ?: return@LaunchedEffect
        colorCache[url] = color
        state.value = color
    }
    return state.value
}

private suspend fun fetchImageBitmap(url: String): ImageBitmap? {
    val response: HttpResponse = try {
        AppKtorClient.instance.get(url)
    } catch (t: Throwable) {
        return null
    }
    if (!response.status.isSuccess()) return null
    val bytes: ByteArray = try {
        response.body()
    } catch (t: Throwable) {
        return null
    }
    return bytesToImageBitmap(bytes)
}

private fun extractVibrant(bitmap: ImageBitmap): Color? {
    val pixels = bitmap.toPixelMap()
    val stepX = (pixels.width / 32).coerceAtLeast(1)
    val stepY = (pixels.height / 32).coerceAtLeast(1)
    val buckets = FloatArray(12) // weighted saturation per 30deg hue bucket
    val sums = Array(12) { FloatArray(3) }
    var y = 0
    while (y < pixels.height) {
        var x = 0
        while (x < pixels.width) {
            val (h, s, l) = rgbToHsl(pixels[x, y])
            if (l >= 0.12f && l <= 0.9f && s >= 0.2f) {
                val bucket = (h / 30f).toInt().coerceIn(0, 11)
                val weight = s * (1f - kotlin.math.abs(l - 0.5f))
                buckets[bucket] += weight
                sums[bucket][0] += h * weight
                sums[bucket][1] += s * weight
                sums[bucket][2] += l * weight
            }
            x += stepX
        }
        y += stepY
    }
    val best = buckets.indices.maxByOrNull { buckets[it] } ?: return null
    val w = buckets[best]
    if (w <= 0f) return null
    val h = sums[best][0] / w
    val s = (sums[best][1] / w).coerceIn(0.45f, 0.85f)
    val l = (sums[best][2] / w).coerceIn(0.42f, 0.58f)
    return hslToColor(h, s, l)
}

/** Returns (hue 0..360, saturation 0..1, lightness 0..1). */
private fun rgbToHsl(color: Color): Triple<Float, Float, Float> {
    val r = color.red
    val g = color.green
    val b = color.blue
    val max = maxOf(r, g, b)
    val min = minOf(r, g, b)
    val l = (max + min) / 2f
    if (max == min) return Triple(0f, 0f, l)
    val d = max - min
    val s = if (l > 0.5f) d / (2f - max - min) else d / (max + min)
    val h = when (max) {
        r -> ((g - b) / d + (if (g < b) 6f else 0f))
        g -> (b - r) / d + 2f
        else -> (r - g) / d + 4f
    } * 60f
    return Triple(h, s, l)
}

private fun hslToColor(h: Float, s: Float, l: Float): Color {
    if (s == 0f) return Color(l, l, l)
    val q = if (l < 0.5f) l * (1f + s) else l + s - l * s
    val p = 2f * l - q
    val hk = h / 360f
    fun hueToRgb(t: Float): Float {
        var tt = t
        if (tt < 0f) tt += 1f
        if (tt > 1f) tt -= 1f
        return when {
            tt < 1f / 6f -> p + (q - p) * 6f * tt
            tt < 1f / 2f -> q
            tt < 2f / 3f -> p + (q - p) * (2f / 3f - tt) * 6f
            else -> p
        }
    }
    return Color(hueToRgb(hk + 1f / 3f), hueToRgb(hk), hueToRgb(hk - 1f / 3f))
}
