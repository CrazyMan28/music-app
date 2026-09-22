package com.crazyman28.musicapp.ui.candidates

import com.crazyman28.musicapp.data.model.SongQuery
import javax.inject.Inject
import javax.inject.Singleton

/**
 * Hands the resolved [SongQuery] from AskScreen to CandidatePickerScreen without round-tripping
 * it through nav-arg string serialization. Cleared once the picker screen consumes it.
 */
@Singleton
class PendingSongQueryHolder @Inject constructor() {
    var pending: SongQuery? = null

    fun take(): SongQuery? = pending.also { pending = null }
}
