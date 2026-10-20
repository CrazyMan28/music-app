package com.crazyman28.musicapp.data.spotify

import java.io.ByteArrayOutputStream
import java.util.zip.ZipEntry
import java.util.zip.ZipOutputStream
import kotlin.test.assertEquals
import kotlin.test.assertTrue
import kotlin.test.Test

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
    fun extendedStreamingHistoryZipBecomesMostPlayedPlaylist() {
        val history = """
            [
              {"ts":"2024-01-01T00:00:00Z","ms_played":200000,"master_metadata_track_name":"Song B","master_metadata_album_artist_name":"Artist B","master_metadata_album_album_name":"Album B"},
              {"ts":"2024-01-02T00:00:00Z","ms_played":180000,"master_metadata_track_name":"Song A","master_metadata_album_artist_name":"Artist A","master_metadata_album_album_name":"Album A"},
              {"ts":"2024-01-03T00:00:00Z","ms_played":190000,"master_metadata_track_name":"Song A","master_metadata_album_artist_name":"Artist A","master_metadata_album_album_name":"Album A"},
              {"ts":"2024-01-04T00:00:00Z","ms_played":2000,"master_metadata_track_name":"Skipped","master_metadata_album_artist_name":"Artist C","master_metadata_album_album_name":"Album C"},
              {"ts":"2024-01-05T00:00:00Z","ms_played":900000,"master_metadata_track_name":null,"episode_name":"A podcast"}
            ]
        """.trimIndent()
        val zip = zipOf(
            "Spotify Extended Streaming History/Streaming_History_Audio_2024.json" to history,
            "Spotify Extended Streaming History/ReadMeFirst_ExtendedStreamingHistory.pdf" to "pdf",
        )

        val result = SpotifyImportParser.parse("my_spotify_data (1).zip", zip)

        assertEquals(1, result.size)
        assertEquals(SpotifyImportParser.MOST_PLAYED_PLAYLIST_NAME, result[0].name)
        assertEquals(
            listOf(ImportedTrack("Song A", "Artist A", "Album A"), ImportedTrack("Song B", "Artist B", "Album B")),
            result[0].tracks,
        )
    }

    @Test
    fun accountDataStreamingHistoryIsUsedWhenThereAreNoPlaylists() {
        val zip = zipOf(
            "Spotify Account Data/StreamingHistory_music_0.json" to
                """[{"endTime":"2024-01-01 10:00","artistName":"Artist","trackName":"Tune","msPlayed":120000}]""",
            "Spotify Account Data/Userdata.json" to """{"username":"me"}""",
        )

        val result = SpotifyImportParser.parse("my_spotify_data.zip", zip)

        assertEquals(listOf(ImportedPlaylist(SpotifyImportParser.MOST_PLAYED_PLAYLIST_NAME, listOf(ImportedTrack("Tune", "Artist")))), result)
    }

    @Test
    fun readsZipNestedInsideZip() {
        val inner = zipOf("Spotify Account Data/YourLibrary.json" to libraryJson)
        val out = ByteArrayOutputStream()
        ZipOutputStream(out).use { zip ->
            zip.putNextEntry(ZipEntry("my_spotify_data.zip"))
            zip.write(inner)
            zip.closeEntry()
        }

        val result = SpotifyImportParser.parse("download.zip", out.toByteArray())

        assertEquals(listOf(SpotifyImportParser.LIKED_SONGS_PLAYLIST_NAME), result.map { it.name })
    }

    @Test
    fun readsStoredZipEntriesWithDataDescriptors() {
        // Stored (uncompressed) entries followed by a data descriptor - ZipInputStream refuses these.
        val content = libraryJson.toByteArray()
        val crc = java.util.zip.CRC32().apply { update(content) }.value
        val name = "YourLibrary.json".toByteArray()
        val buf = java.nio.ByteBuffer.allocate(4096).order(java.nio.ByteOrder.LITTLE_ENDIAN)
        buf.putInt(0x04034b50).putShort(20).putShort(0x08).putShort(0).putShort(0).putShort(0)
            .putInt(0).putInt(0).putInt(0).putShort(name.size.toShort()).putShort(0).put(name).put(content)
        buf.putInt(0x08074b50).putInt(crc.toInt()).putInt(content.size).putInt(content.size)
        val cdOffset = buf.position()
        buf.putInt(0x02014b50).putShort(20).putShort(20).putShort(0x08).putShort(0).putShort(0).putShort(0)
            .putInt(crc.toInt()).putInt(content.size).putInt(content.size).putShort(name.size.toShort())
            .putShort(0).putShort(0).putShort(0).putShort(0).putInt(0).putInt(0).put(name)
        val cdSize = buf.position() - cdOffset
        buf.putInt(0x06054b50).putShort(0).putShort(0).putShort(1).putShort(1).putInt(cdSize).putInt(cdOffset).putShort(0)
        val zip = buf.array().copyOf(buf.position())

        val result = SpotifyImportParser.parse("my_spotify_data.zip", zip)

        assertEquals(listOf(SpotifyImportParser.LIKED_SONGS_PLAYLIST_NAME), result.map { it.name })
    }

    @Test
    fun streamsLargeHistoryFilesAndHandlesTrickyStrings() {
        val plays = StringBuilder("[\n")
        repeat(50_000) { i ->
            if (i > 0) plays.append(",\n")
            val name = if (i % 2 == 0) "Song, [with] {brackets} \\\"quoted\\\"" else "Other ${i % 7}"
            plays.append("""{"ts":"2024-01-01T00:00:00Z","platform":"android","ms_played":${60_000 + i},""" +
                """"master_metadata_track_name":"$name","master_metadata_album_artist_name":"Band","master_metadata_album_album_name":"LP","spotify_track_uri":"spotify:track:$i"}""")
        }
        plays.append("\n]")
        val zip = zipOf(
            "Spotify Extended Streaming History/Streaming_History_Audio_2023_0.json" to plays.toString(),
            "Spotify Extended Streaming History/Streaming_History_Video_2023.json" to "[]",
        )

        val result = SpotifyImportParser.parse("my_spotify_data.zip", zip)

        assertEquals(1, result.size)
        assertEquals("Song, [with] {brackets} \"quoted\"", result[0].tracks.first().title)
        assertEquals(8, result[0].tracks.size)
    }

    @Test
    fun reportSaysWhatWasInTheFileWhenNothingImports() {
        val zip = zipOf(
            "Spotify Account Data/Userdata.json" to """{"username":"me"}""",
            "Spotify Account Data/Identity.json" to """{"displayName":"me"}""",
        )

        val report = SpotifyImportParser.parseWithReport("my_spotify_data.zip", zip)

        assertTrue(report.playlists.isEmpty())
        assertEquals(listOf("Userdata.json", "Identity.json"), report.filesSeen)
        assertTrue("Userdata.json" in report.describe())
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
