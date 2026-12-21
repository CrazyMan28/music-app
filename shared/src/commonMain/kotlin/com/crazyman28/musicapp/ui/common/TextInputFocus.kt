package com.crazyman28.musicapp.ui.common

import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.remember
import androidx.compose.ui.Modifier
import androidx.compose.ui.composed
import androidx.compose.ui.focus.onFocusChanged

/**
 * Whether a text field has keyboard focus anywhere in the app. The desktop window's shortcuts
 * read it so Space and the arrow keys type and move the caret instead of controlling playback.
 * Every text field in the app applies [trackTextInputFocus].
 */
object TextInputFocus {
    private val focused = mutableSetOf<Any>()

    val isActive: Boolean get() = synchronized(focused) { focused.isNotEmpty() }

    internal fun set(token: Any, isFocused: Boolean) {
        synchronized(focused) { if (isFocused) focused += token else focused -= token }
    }
}

/**
 * Reports this text field's focus to [TextInputFocus]. A field removed while focused (a sheet
 * closing) gets no "unfocused" callback, so leaving the composition also clears it.
 */
fun Modifier.trackTextInputFocus(): Modifier = composed {
    val token = remember { Any() }
    DisposableEffect(token) { onDispose { TextInputFocus.set(token, false) } }
    onFocusChanged { TextInputFocus.set(token, it.isFocused) }
}
