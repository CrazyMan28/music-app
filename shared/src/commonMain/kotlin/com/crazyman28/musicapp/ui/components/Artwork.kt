package com.crazyman28.musicapp.ui.components

import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.aspectRatio
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.size
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.rounded.MusicNote
import androidx.compose.material3.Icon
import androidx.compose.runtime.Composable
import androidx.compose.runtime.remember
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import com.crazyman28.musicapp.ui.theme.MusicTheme
import androidx.compose.ui.graphics.Shape
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.unit.Dp
import coil3.compose.AsyncImage
import coil3.compose.LocalPlatformContext
import coil3.request.ImageRequest
import coil3.request.crossfade
import com.crazyman28.musicapp.ui.theme.Shapes
import kotlin.math.abs

/** Deterministic two-stop gradient per [seed] so songs without artwork still look distinct. */
private val PlaceholderGradients = listOf(
    Color(0xFF3B1D7A) to Color(0xFF8B5CF6),
    Color(0xFF1E3A8A) to Color(0xFF6366F1),
    Color(0xFF6B1D5C) to Color(0xFFD946EF),
    Color(0xFF0F4C5C) to Color(0xFF14B8A6),
    Color(0xFF7A2E1D) to Color(0xFFF97316),
    Color(0xFF3F1D4E) to Color(0xFFEC4899),
)

fun placeholderBrush(seed: String?): Brush {
    val (a, b) = PlaceholderGradients[abs((seed ?: "").hashCode()) % PlaceholderGradients.size]
    return Brush.linearGradient(listOf(a, b))
}

/**
 * Square artwork with a generated gradient placeholder underneath; the image crossfades in on
 * top once loaded, and the placeholder simply stays visible if loading fails.
 */
@Composable
fun Artwork(
    url: String?,
    modifier: Modifier = Modifier,
    seed: String? = url,
    shape: Shape = Shapes.artworkSmall,
    contentDescription: String? = null,
    placeholderIcon: ImageVector = Icons.Rounded.MusicNote,
) {
    val context = LocalPlatformContext.current
    val request = remember(url) {
        url?.takeIf { it.isNotBlank() }?.let {
            ImageRequest.Builder(context).data(it).crossfade(220).build()
        }
    }
    Box(
        modifier = modifier
            .clip(shape)
            .background(placeholderBrush(seed)),
        contentAlignment = Alignment.Center,
    ) {
        Icon(
            imageVector = placeholderIcon,
            contentDescription = null,
            tint = MusicTheme.colors.onMedia.copy(alpha = 0.55f),
            modifier = Modifier.fillMaxSize(0.38f),
        )
        if (request != null) {
            AsyncImage(
                model = request,
                contentDescription = contentDescription,
                contentScale = ContentScale.Crop,
                modifier = Modifier.fillMaxSize(),
            )
        }
    }
}

@Composable
fun Artwork(
    url: String?,
    size: Dp,
    modifier: Modifier = Modifier,
    seed: String? = url,
    shape: Shape = Shapes.artworkSmall,
    contentDescription: String? = null,
) = Artwork(
    url = url,
    modifier = modifier.size(size),
    seed = seed,
    shape = shape,
    contentDescription = contentDescription,
)

/**
 * 2x2 mosaic of up to four artworks (Spotify-style playlist cover). Falls back to a single
 * artwork when there are fewer than four distinct images, and to [emptyIcon] when there are none.
 */
@Composable
fun ArtworkMosaic(
    urls: List<String?>,
    seed: String,
    modifier: Modifier = Modifier,
    shape: Shape = Shapes.artworkMedium,
    emptyIcon: ImageVector = Icons.Rounded.MusicNote,
) {
    val distinct = remember(urls) { urls.filterNotNull().filter { it.isNotBlank() }.distinct() }
    Box(modifier = modifier.aspectRatio(1f).clip(shape)) {
        when {
            distinct.size >= 4 -> Column(Modifier.fillMaxSize()) {
                for (row in 0 until 2) {
                    Row(Modifier.fillMaxWidth().weight(1f)) {
                        for (col in 0 until 2) {
                            Artwork(
                                url = distinct[row * 2 + col],
                                shape = androidx.compose.ui.graphics.RectangleShape,
                                modifier = Modifier.weight(1f).fillMaxSize(),
                            )
                        }
                    }
                }
            }
            distinct.isNotEmpty() -> Artwork(
                url = distinct.first(),
                seed = seed,
                shape = androidx.compose.ui.graphics.RectangleShape,
                modifier = Modifier.fillMaxSize(),
            )
            else -> Artwork(
                url = null,
                seed = seed,
                shape = androidx.compose.ui.graphics.RectangleShape,
                placeholderIcon = emptyIcon,
                modifier = Modifier.fillMaxSize(),
            )
        }
    }
}

/** Convenience for places that need an icon-only tile at the artwork size (e.g. "Liked songs"). */
@Composable
fun GradientIconTile(
    icon: ImageVector,
    brush: Brush,
    modifier: Modifier = Modifier,
    shape: Shape = Shapes.artworkMedium,
    iconFraction: Float = 0.4f,
) {
    Box(
        modifier = modifier.clip(shape).background(brush),
        contentAlignment = Alignment.Center,
    ) {
        Icon(icon, contentDescription = null, tint = MusicTheme.colors.onMedia, modifier = Modifier.fillMaxSize(iconFraction))
    }
}

