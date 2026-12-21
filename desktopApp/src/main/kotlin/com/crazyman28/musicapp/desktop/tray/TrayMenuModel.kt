package com.crazyman28.musicapp.desktop.tray

/** One entry of the tray icon's menu; null [label] is a separator. */
data class TrayEntry(val id: TrayAction?, val label: String?, val enabled: Boolean = true, val checked: Boolean? = null)

enum class TrayAction { PLAY_PAUSE, NEXT, PREVIOUS, SHOW, MINI_PLAYER, QUIT }

/** The tray menu for the current state, so its wording can be tested without a system tray. */
object TrayMenuModel {
    fun entries(isPlaying: Boolean, hasMedia: Boolean, miniPlayerOpen: Boolean): List<TrayEntry> = listOf(
        TrayEntry(TrayAction.PLAY_PAUSE, if (isPlaying) "Pause" else "Play", enabled = hasMedia),
        TrayEntry(TrayAction.NEXT, "Next", enabled = hasMedia),
        TrayEntry(TrayAction.PREVIOUS, "Previous", enabled = hasMedia),
        TrayEntry(null, null),
        TrayEntry(TrayAction.SHOW, "Show MusicApp"),
        TrayEntry(TrayAction.MINI_PLAYER, "Mini player", checked = miniPlayerOpen),
        TrayEntry(null, null),
        TrayEntry(TrayAction.QUIT, "Quit"),
    )

    /** The tray icon's tooltip: what is playing, or the app's name. */
    fun tooltip(title: String, artist: String, hasMedia: Boolean): String = when {
        !hasMedia || title.isBlank() -> "MusicApp"
        artist.isBlank() -> title
        else -> "$title - $artist"
    }
}
