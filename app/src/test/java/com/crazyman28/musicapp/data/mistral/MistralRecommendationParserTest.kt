package com.crazyman28.musicapp.data.mistral

import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test

class MistralRecommendationParserTest {

    @Test
    fun `parses summary and songs with reasons`() {
        val json = """
            {"summary":"Dark, distorted phonk built for night drives.",
             "songs":[
               {"title":"Murder In My Mind","artist":"Kordhell","reason":"Heavy cowbell and distorted 808s."},
               {"title":"Close Eyes","artist":"DVRST","reason":"Signature drift-phonk anthem."}
             ]}
        """.trimIndent()

        val result = MistralRecommendationParser.parse(json)

        assertEquals("Dark, distorted phonk built for night drives.", result?.summary)
        assertEquals(2, result?.songs?.size)
        assertEquals("Kordhell", result?.songs?.first()?.artist)
        assertEquals("Signature drift-phonk anthem.", result?.songs?.get(1)?.reason)
    }

    @Test
    fun `slices JSON out of surrounding prose`() {
        val wrapped = "Here you go!\n{\"songs\":[{\"title\":\"Stronger\",\"artist\":\"Kanye West\"}]}\nEnjoy"

        val result = MistralRecommendationParser.parse(wrapped)

        assertEquals("Stronger", result?.songs?.single()?.title)
        assertEquals("", result?.summary)
    }

    @Test
    fun `drops blank titles and duplicates`() {
        val json = """
            {"songs":[
              {"title":"","artist":"Nobody"},
              {"title":"Lose Yourself","artist":"Eminem"},
              {"title":"lose yourself","artist":"eminem"}
            ]}
        """.trimIndent()

        val result = MistralRecommendationParser.parse(json)

        assertEquals(1, result?.songs?.size)
    }

    @Test
    fun `returns null when there are no usable songs`() {
        assertNull(MistralRecommendationParser.parse("{\"songs\":[]}"))
        assertNull(MistralRecommendationParser.parse("not json at all"))
    }

    @Test
    fun `caps the list length`() {
        val songs = (1..20).joinToString(",") { "{\"title\":\"Song $it\",\"artist\":\"A\"}" }
        val result = MistralRecommendationParser.parse("{\"songs\":[$songs]}")
        assertEquals(MistralRecommendationParser.MAX_SONGS, result?.songs?.size)
    }

    @Test
    fun `salvages complete songs from an answer cut off mid-JSON`() {
        val truncated = """
            {"summary": "Late-night \"lo-fi\" beats.", "songs": [
              {"title": "Snowman", "artist": "WYS", "reason": "Soft keys."},
              {"title": "Coffee", "artist": "beabadoobee", "reason": "Warm and hazy."},
              {"title": "Sunset Lov
        """.trimIndent()

        val result = MistralRecommendationParser.parse(truncated)

        assertEquals(listOf("Snowman", "Coffee"), result?.songs?.map { it.title })
        assertEquals("Late-night \"lo-fi\" beats.", result?.summary)
    }
}
