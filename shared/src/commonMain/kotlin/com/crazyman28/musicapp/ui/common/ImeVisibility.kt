package com.crazyman28.musicapp.ui.common

import androidx.compose.runtime.Composable

/** Android: whether the on-screen keyboard is currently showing. Desktop: always false (no IME
 * overlay - a hardware keyboard is always present). */
@Composable
expect fun rememberImeVisible(): Boolean
