package com.crazyman28.musicapp.data.mistral

import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class MistralQueryParserTest {

    @Test
    fun `parses clean JSON`() {
        val json = """
            {"title":"Blinding Lights","artist":"The Weeknd","alternates":[],"search_query":"Blinding Lights The Weeknd"}
        """.trimIndent()

        val result = MistralQueryParser.parse(json)

        assertEquals("Blinding Lights", result?.title)
        assertEquals("The Weeknd", result?.artist)
        assertEquals("Blinding Lights The Weeknd", result?.searchQuery)
    }

    @Test
    fun `parses JSON wrapped in prose via brace slicing`() {
        val wrapped = """
            Sure, here you go:
            {"title":"Blinding Lights","artist":"The Weeknd","alternates":[]}
            Hope that helps!
        """.trimIndent()

        val result = MistralQueryParser.parse(wrapped)

        assertEquals("Blinding Lights", result?.title)
    }

    @Test
    fun `missing title returns null`() {
        val json = """{"artist":"The Weeknd"}"""

        assertNull(MistralQueryParser.parse(json))
    }

    @Test
    fun `blank title returns null`() {
        val json = """{"title":"   ","artist":"The Weeknd"}"""

        assertNull(MistralQueryParser.parse(json))
    }

    @Test
    fun `alternates given as bare string is coerced into a single alternate`() {
        val json = """{"title":"Blinding Lights","artist":"","alternates":"Save Your Tears"}"""

        val result = MistralQueryParser.parse(json)

        assertEquals(1, result?.alternates?.size)
        assertEquals("Save Your Tears", result?.alternates?.first()?.title)
    }

    @Test
    fun `alternates are capped at three`() {
        val json = """
            {"title":"A","artist":"B","alternates":[
                {"title":"1","artist":""},{"title":"2","artist":""},
                {"title":"3","artist":""},{"title":"4","artist":""}
            ]}
        """.trimIndent()

        val result = MistralQueryParser.parse(json)

        assertEquals(3, result?.alternates?.size)
    }

    @Test
    fun `malformed JSON with no braces returns null`() {
        assertNull(MistralQueryParser.parse("not json at all"))
    }

    @Test
    fun `missing search_query falls back to title plus artist`() {
        val json = """{"title":"Blinding Lights","artist":"The Weeknd"}"""

        val result = MistralQueryParser.parse(json)

        assertTrue(result?.searchQuery == "Blinding Lights The Weeknd")
    }
}
