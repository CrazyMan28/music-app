package com.crazyman28.musicapp.ui.library

import org.junit.Assert.assertEquals
import org.junit.Test

class ImportStatusTest {

    @Test
    fun doneMessageMentionsMissingSongsOnlyWhenThereAreSome() {
        assertEquals(
            "Imported 12 songs into 2 playlists. They're downloading below.",
            importDoneMessage(queued = 12, playlists = 2, missing = 0),
        )
        assertEquals(
            "Imported 1 song into 1 playlist. They're downloading below. 3 couldn't be found.",
            importDoneMessage(queued = 1, playlists = 1, missing = 3),
        )
    }
}
