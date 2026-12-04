package com.crazyman28.musicapp.data.db

import java.io.File
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertTrue

class SchemaVersionTest {
    // Gradle runs module tests with the module directory as the working directory.
    private val schemaDir = File("schemas/com.crazyman28.musicapp.data.db.AppDatabase")

    @Test
    fun `the version constant matches the newest exported schema`() {
        val newest = schemaDir.listFiles { f -> f.name.matches(Regex("\\d+\\.json")) }!!
            .maxOf { it.nameWithoutExtension.toInt() }

        assertEquals(newest, AppDatabaseInfo.SCHEMA_VERSION, "export the new schema and keep AppDatabaseInfo in step")
    }

    @Test
    fun `every version has an exported schema so migrations can be tested`() {
        (1..AppDatabaseInfo.SCHEMA_VERSION).forEach { version ->
            val file = File(schemaDir, "$version.json")
            assertTrue(file.isFile, "missing $file")
            assertTrue(Regex("\"version\"\\s*:\\s*$version\\b").containsMatchIn(file.readText()), "$file declares another version")
        }
    }
}
