package com.crazyman28.musicapp.data.newpipe

import com.crazyman28.musicapp.data.newpipe.NewPipeStreamResolver.Companion.isSameSong
import kotlin.test.Test
import kotlin.test.assertFalse
import kotlin.test.assertTrue

class SameSongMatchTest {
    @Test
    fun matchesOtherUploadsOfTheSameSong() {
        assertTrue(isSameSong("Hip Hop", "Dead Prez - Hip Hop (Uncensored)"))
        assertTrue(isSameSong("dead prez - Hip Hop (Digital Video)", "Dead Prez - Hip Hop (Uncensored)"))
        assertTrue(isSameSong("Ogryzek - AURA (PHONK)", "Ogryzek - AURA (Official Music Video)"))
    }

    @Test
    fun rejectsDifferentSongs() {
        assertFalse(isSameSong("Hip Hop", "Dead Prez - Police State"))
        assertFalse(isSameSong("(Official Video)", "Anything at all"))
    }
}
