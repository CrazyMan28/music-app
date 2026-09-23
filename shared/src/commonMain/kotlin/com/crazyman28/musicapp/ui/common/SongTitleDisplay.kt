package com.crazyman28.musicapp.ui.common

import com.crazyman28.musicapp.data.db.SongEntity
import com.crazyman28.musicapp.playback.PlaybackUiState

/** Title as shown in the UI (artist prefix / "Official Video" noise removed). */
val SongEntity.displayTitle: String get() = SongTitles.clean(title, artist)

val PlaybackUiState.displayTitle: String get() = SongTitles.clean(title, artist)
