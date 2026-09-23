package com.crazyman28.musicapp.data.spotify

import java.io.ByteArrayOutputStream
import java.util.zip.ZipEntry
import java.util.zip.ZipOutputStream
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test

class SpotifyImportParserTest {

    private val playlistJson = """
        {
          "playlists": [
            {
              "name": "Gym",
              "lastModifiedDate": "2026-01-02",
              "items": [
                { "track": { "trackName": "Blinding Lights", "artistName": "The Weeknd", "albumName": "After Hours", "trackUri": "spotify:track:1" },
                  "episode": null, "localTrack": null, "addedDate": "2026-01-01" },
                { "track": null, "episode": { "episodeName": "Some podcast" }, "localTrack": null },
                { "track": null, "episode": null,
                  "localTrack": { "uri": "spotify:local:My+Band:Demo:Garage+Song:201" } },
                { "track": { "trackName": "Blinding Lights", "artistName": "The Weeknd", "albumName": "After Hours" } }
              ],
              "description": null,
              "numberOfFollowers": 0
            },
            { "name": "Empty", "items": [] }
          ]
        }
    """.trimIndent()

    private val libraryJson = """
        {
          "tracks": [
            { "artist": "Daft Punk", "album": "Discovery", "track": "One More Time", "uri": "spotify:track:2" }
          ],
          "albums": [], "artists": []
        }
    """.trimIndent()

    @Test
    fun parsesDataExportPlaylistsSkippingEpisodesDuplicatesAndEmptyPlaylists() {
        val result = SpotifyImportParser.parse("Playlist1.json", playlistJson.toByteArray())

        assertEquals(1, result.size)
        assertEquals("Gym", result[0].name)
        assertEquals(
            listOf(
                ImportedTrack("Blinding Lights", "The Weeknd", "After Hours"),
                ImportedTrack("Garage Song", "My Band", "Demo"),
            ),
            result[0].tracks,
        )
    }

    @Test
    fun parsesLikedSongsFromYourLibrary() {
        val result = SpotifyImportParser.parse("YourLibrary.json", libraryJson.toByteArray())

        assertEquals(listOf(ImportedPlaylist(SpotifyImportParser.LIKED_SONGS_PLAYLIST_NAME, listOf(ImportedTrack("One More Time", "Daft Punk", "Discovery")))), result)
    }

    @Test
    fun parsesTheWholeDataExportZipAndIgnoresOtherFiles() {
        val zip = zipOf(
            "Spotify Account Data/Playlist1.json" to playlistJson,
            "Spotify Account Data/YourLibrary.json" to libraryJson,
            "Spotify Account Data/StreamingHistory_music_0.json" to """[{"trackName":"x","artistName":"y","msPlayed":1}]""",
            "Spotify Account Data/Userdata.json" to """{"username":"me"}""",
            "__MACOSX/Spotify Account Data/._Playlist1.json" to "garbage",
            "Spotify Account Data/ReadMeFirst.pdf" to "pdf",
        )

        val result = SpotifyImportParser.parse("my_spotify_data.zip", zip)

        assertEquals(listOf("Gym", SpotifyImportParser.LIKED_SONGS_PLAYLIST_NAME), result.map { it.name })
    }

    @Test
    fun parsesExportifyCsvUsingFileNameAsPlaylistAndFirstArtist() {
        val csv = "﻿\"Track URI\",\"Track Name\",\"Artist URI(s)\",\"Artist Name(s)\",\"Album Name\"\r\n" +
            "\"spotify:track:1\",\"Stay (with Justin Bieber)\",\"a,b\",\"The Kid LAROI,Justin Bieber\",\"F*CK LOVE 3\"\r\n" +
            "\"spotify:track:2\",\"Song, With Comma\",\"c\",\"Someone\",\"Album \"\"Quoted\"\"\"\r\n"

        val result = SpotifyImportParser.parse("road_trip.csv", csv.toByteArray())

        assertEquals(1, result.size)
        assertEquals("road trip", result[0].name)
        assertEquals(
            listOf(
                ImportedTrack("Stay (with Justin Bieber)", "The Kid LAROI", "F*CK LOVE 3"),
                ImportedTrack("Song, With Comma", "Someone", "Album \"Quoted\""),
            ),
            result[0].tracks,
        )
    }

    @Test
    fun groupsTuneMyMusicCsvByPlaylistColumn() {
        val csv = """
            Track name,Artist name,Album,Playlist name,Type,ISRC
            Song A,Artist A,Album A,Chill,Playlist,X1
            Song B,Artist B,Album B,Party,Playlist,X2
            Song C,Artist C,Album C,Chill,Playlist,X3
        """.trimIndent()

        val result = SpotifyImportParser.parse("My Spotify Library.csv", csv.toByteArray())

        assertEquals(listOf("Chill", "Party"), result.map { it.name })
        assertEquals(listOf("Song A", "Song C"), result[0].tracks.map { it.title })
    }

    @Test
    fun unrelatedFilesYieldNothing() {
        assertTrue(SpotifyImportParser.parse("notes.txt", "hello world".toByteArray()).isEmpty())
        assertTrue(SpotifyImportParser.parse("Userdata.json", """{"username":"me"}""".toByteArray()).isEmpty())
        assertTrue(SpotifyImportParser.parse("broken.json", "{ not json".toByteArray()).isEmpty())
    }

    private fun zipOf(vararg entries: Pair<String, String>): ByteArray {
        val out = ByteArrayOutputStream()
        ZipOutputStream(out).use { zip ->
            for ((name, content) in entries) {
                zip.putNextEntry(ZipEntry(name))
                zip.write(content.toByteArray())
                zip.closeEntry()
            }
        }
        return out.toByteArray()
    }
}
