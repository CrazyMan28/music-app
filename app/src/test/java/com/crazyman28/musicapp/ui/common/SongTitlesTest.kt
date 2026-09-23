package com.crazyman28.musicapp.ui.common

import org.junit.Assert.assertEquals
import org.junit.Test

class SongTitlesTest {

    @Test
    fun `strips artist prefix and official tags`() {
        assertEquals("Blinding Lights", SongTitles.clean("The Weeknd - Blinding Lights (Official Audio)", "The Weeknd"))
        assertEquals("Murder In My Mind", SongTitles.clean("Kordhell - Murder In My Mind [Official Visualizer]", "Kordhell"))
    }

    @Test
    fun `keeps meaningful qualifiers`() {
        assertEquals("Levitating (feat. DaBaby)", SongTitles.clean("Levitating (feat. DaBaby) [Official Music Video]", "Dua Lipa"))
        assertEquals("MURDER IN MY MIND (Slowed + Reverb)", SongTitles.clean("MURDER IN MY MIND (Slowed + Reverb)", "phonk archive"))
        assertEquals(
            "Sunflower (Spider-Man: Into the Spider-Verse)",
            SongTitles.clean("Sunflower (Spider-Man: Into the Spider-Verse)", "Post Malone, Swae Lee"),
        )
    }

    @Test
    fun `leaves a dash alone when the prefix is not the artist`() {
        assertEquals("Pt. 1 - The Beginning", SongTitles.clean("Pt. 1 - The Beginning", "Someone"))
    }

    @Test
    fun `handles featured artist lists and unbracketed noise`() {
        assertEquals("Sunflower", SongTitles.clean("Post Malone - Sunflower | Lyrics", "Post Malone, Swae Lee"))
        assertEquals("Numb", SongTitles.clean("Linkin Park - Numb Official Music Video", "Linkin Park"))
        assertEquals("Numb", SongTitles.clean("Numb (Official Video) [4K Upgrade]", "Linkin Park"))
    }

    @Test
    fun `never returns blank`() {
        assertEquals("(Official Video)", SongTitles.clean("(Official Video)", ""))
        assertEquals("Close Eyes", SongTitles.clean("Close Eyes", ""))
    }
}
