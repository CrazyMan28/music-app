package com.crazyman28.musicapp.ui.candidates

import com.crazyman28.musicapp.data.model.SongQuery

/**
 * Hands the resolved [SongQuery] from AskScreen to CandidatePickerScreen without round-tripping
 * it through nav-arg string serialization. Cleared once the picker screen consumes it.
 */
class PendingSongQueryHolder() {
    var pending: SongQuery? = null

    fun take(): SongQuery? = pending.also { pending = null }
}
