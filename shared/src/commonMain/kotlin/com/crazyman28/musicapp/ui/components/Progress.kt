package com.crazyman28.musicapp.ui.components

import androidx.compose.animation.core.LinearEasing
import androidx.compose.animation.core.animateFloat
import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.animation.core.infiniteRepeatable
import androidx.compose.animation.core.rememberInfiniteTransition
import androidx.compose.animation.core.tween
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.gestures.detectHorizontalDragGestures
import androidx.compose.foundation.gestures.detectTapGestures
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableFloatStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.geometry.CornerRadius
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.StrokeCap
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.semantics.ProgressBarRangeInfo
import androidx.compose.ui.semantics.progressBarRangeInfo
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.semantics.setProgress
import androidx.compose.ui.semantics.stateDescription
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import com.crazyman28.musicapp.ui.theme.MusicTheme

/**
 * Circular progress ring with a gradient sweep. `progress == null` renders an indeterminate
 * spinning arc (e.g. while a stream is being resolved).
 */
@Composable
fun ProgressRing(
    progress: Float?,
    modifier: Modifier = Modifier,
    size: Dp = 40.dp,
    strokeWidth: Dp = 3.dp,
    trackColor: Color = MusicTheme.colors.surfaceHighest,
    content: @Composable () -> Unit = {},
) {
    val colors = MusicTheme.colors
    val animated by animateFloatAsState((progress ?: 0f).coerceIn(0f, 1f), tween(400), label = "ring")
    val spin = rememberInfiniteTransition(label = "ringSpin")
    val rotation by spin.animateFloat(0f, 360f, infiniteRepeatable(tween(1000, easing = LinearEasing)), label = "rot")
    Box(
        modifier = modifier
            .size(size)
            .semantics {
                progressBarRangeInfo = if (progress == null) ProgressBarRangeInfo.Indeterminate
                else ProgressBarRangeInfo(animated, 0f..1f)
            },
        contentAlignment = Alignment.Center,
    ) {
        Canvas(Modifier.size(size)) {
            val stroke = strokeWidth.toPx()
            val inset = stroke / 2
            val arcSize = Size(this.size.width - stroke, this.size.height - stroke)
            drawArc(trackColor, 0f, 360f, false, Offset(inset, inset), arcSize, style = Stroke(stroke))
            val brush = Brush.sweepGradient(listOf(colors.accentSecondary, colors.accent, colors.accentSecondary))
            if (progress == null) {
                drawArc(brush, rotation - 90f, 90f, false, Offset(inset, inset), arcSize, style = Stroke(stroke, cap = StrokeCap.Round))
            } else {
                drawArc(brush, -90f, 360f * animated, false, Offset(inset, inset), arcSize, style = Stroke(stroke, cap = StrokeCap.Round))
            }
        }
        content()
    }
}

/** Thin rounded gradient bar; animates between values. `progress == null` = indeterminate sweep. */
@Composable
fun GradientProgressBar(
    progress: Float?,
    modifier: Modifier = Modifier,
    height: Dp = 4.dp,
    trackColor: Color = MusicTheme.colors.surfaceHighest,
    brush: Brush = MusicTheme.colors.accentHorizontalGradient,
) {
    val animated by animateFloatAsState((progress ?: 0f).coerceIn(0f, 1f), tween(350), label = "bar")
    val sweep = rememberInfiniteTransition(label = "barSweep")
    val offset by sweep.animateFloat(-0.4f, 1f, infiniteRepeatable(tween(1100, easing = LinearEasing)), label = "sweep")
    Canvas(
        modifier = modifier
            .fillMaxWidth()
            .height(height)
            .semantics {
                progressBarRangeInfo = if (progress == null) ProgressBarRangeInfo.Indeterminate
                else ProgressBarRangeInfo(animated, 0f..1f)
            },
    ) {
        val r = CornerRadius(size.height / 2)
        drawRoundRect(trackColor, cornerRadius = r)
        if (progress == null) {
            val w = size.width * 0.4f
            drawRoundRect(brush, topLeft = Offset(size.width * offset, 0f), size = Size(w, size.height), cornerRadius = r)
        } else if (animated > 0f) {
            drawRoundRect(brush, size = Size(size.width * animated, size.height), cornerRadius = r)
        }
    }
}

/**
 * Player seek bar: tap or drag anywhere to scrub; the thumb grows while dragging. Shows elapsed
 * and remaining time below. Accessible via progress semantics + setProgress.
 */
@Composable
fun SeekBar(
    positionMs: Long,
    durationMs: Long,
    onSeek: (Long) -> Unit,
    modifier: Modifier = Modifier,
    activeColor: Color = MusicTheme.colors.onMedia,
    inactiveColor: Color = MusicTheme.colors.onMedia.copy(alpha = 0.18f),
    labelColor: Color = MusicTheme.colors.onMedia.copy(alpha = 0.65f),
    /** The desktop player bar shows the times beside the bar instead of under it. */
    showLabels: Boolean = true,
) {
    var dragging by remember { mutableStateOf(false) }
    var dragFraction by remember { mutableFloatStateOf(0f) }
    val enabled = durationMs > 0
    val fraction = when {
        !enabled -> 0f
        dragging -> dragFraction
        else -> (positionMs.toFloat() / durationMs).coerceIn(0f, 1f)
    }
    val thumbRadius by animateFloatAsState(if (dragging) 8f else 5f, tween(150), label = "thumb")
    val trackHeight by animateFloatAsState(if (dragging) 6f else 4f, tween(150), label = "track")

    Column(modifier) {
        Canvas(
            modifier = Modifier
                .fillMaxWidth()
                .height(32.dp)
                .semantics {
                    stateDescription = "${formatDuration((fraction * durationMs).toLong())} of ${formatDuration(durationMs)}"
                    progressBarRangeInfo = ProgressBarRangeInfo(fraction, 0f..1f)
                    if (enabled) {
                        setProgress { target ->
                            onSeek((target.coerceIn(0f, 1f) * durationMs).toLong()); true
                        }
                    }
                }
                .pointerInput(enabled, durationMs) {
                    if (!enabled) return@pointerInput
                    detectTapGestures { offset ->
                        onSeek(((offset.x / size.width).coerceIn(0f, 1f) * durationMs).toLong())
                    }
                }
                .pointerInput(enabled, durationMs) {
                    if (!enabled) return@pointerInput
                    detectHorizontalDragGestures(
                        onDragStart = { offset ->
                            dragging = true
                            dragFraction = (offset.x / size.width).coerceIn(0f, 1f)
                        },
                        onDragEnd = {
                            onSeek((dragFraction * durationMs).toLong())
                            dragging = false
                        },
                        onDragCancel = { dragging = false },
                        onHorizontalDrag = { change, _ ->
                            dragFraction = (change.position.x / size.width).coerceIn(0f, 1f)
                        },
                    )
                },
        ) {
            val h = trackHeight.dp.toPx()
            val y = size.height / 2
            val r = CornerRadius(h / 2)
            drawRoundRect(inactiveColor, topLeft = Offset(0f, y - h / 2), size = Size(size.width, h), cornerRadius = r)
            drawRoundRect(activeColor, topLeft = Offset(0f, y - h / 2), size = Size(size.width * fraction, h), cornerRadius = r)
            if (enabled) drawCircle(activeColor, thumbRadius.dp.toPx(), Offset(size.width * fraction, y))
        }
        if (showLabels) Row(Modifier.fillMaxWidth().padding(top = 2.dp)) {
            Text(
                formatDuration((fraction * durationMs).toLong()),
                style = MaterialTheme.typography.labelMedium,
                color = labelColor,
                modifier = Modifier.weight(1f),
            )
            Text(
                if (enabled) "-" + formatDuration(durationMs - (fraction * durationMs).toLong()) else "--:--",
                style = MaterialTheme.typography.labelMedium,
                color = labelColor,
            )
        }
    }
}

fun formatDuration(ms: Long): String {
    if (ms <= 0L) return "0:00"
    val totalSec = ms / 1000
    val h = totalSec / 3600
    val m = (totalSec % 3600) / 60
    val s = totalSec % 60
    return if (h > 0) "%d:%02d:%02d".format(h, m, s) else "%d:%02d".format(m, s)
}
