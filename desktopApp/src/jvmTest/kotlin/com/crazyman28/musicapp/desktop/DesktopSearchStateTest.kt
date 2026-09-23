package com.crazyman28.musicapp.desktop

import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertNull

class DesktopSearchStateTest {

    @Test
    fun blankQueryIsRejectedWithValidationFeedback() {
        val state = DesktopSearchState().submit("   ")

        assertNull(state.submittedQuery)
        assertEquals("Enter a song or artist to search.", state.validationMessage)
    }

    @Test
    fun submittedQueryIsTrimmed() {
        val state = DesktopSearchState().submit("  Daft Punk - Voyager  ")

        assertEquals("Daft Punk - Voyager", state.submittedQuery)
        assertNull(state.validationMessage)
    }

    @Test
    fun latestSubmissionReplacesPreviousSubmission() {
        val state = DesktopSearchState()
            .submit("First song")
            .submit("Second song")

        assertEquals("Second song", state.submittedQuery)
        assertNull(state.validationMessage)
    }
}
