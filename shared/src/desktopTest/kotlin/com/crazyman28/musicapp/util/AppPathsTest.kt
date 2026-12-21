package com.crazyman28.musicapp.util

import java.io.File
import java.nio.file.Files
import java.nio.file.attribute.PosixFilePermission
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertTrue

class AppPathsTest {
    private val noEnv: (String) -> String? = { null }

    @Test
    fun `windows keeps the historical location so existing installs keep their data`() {
        val paths = AppPaths(os = "Windows 11", home = "C:/Users/me", env = noEnv)

        assertEquals(File("C:/Users/me", "AppData/Local/MusicApp"), paths.dataDir)
        assertEquals(File(paths.dataDir, "music-app.db"), paths.dbFile)
        assertEquals(File(paths.dataDir, "music"), paths.musicDir)
        assertEquals(File(paths.dataDir, "secrets"), paths.secretsDir)
    }

    @Test
    fun `linux defaults to the local share directory`() {
        val paths = AppPaths(os = "Linux", home = "/home/me", env = noEnv)

        assertEquals(File("/home/me/.local/share", "musicapp"), paths.dataDir)
    }

    @Test
    fun `linux honours an absolute XDG_DATA_HOME`() {
        val paths = AppPaths(os = "Linux", home = "/home/me", env = { if (it == "XDG_DATA_HOME") "/data/xdg" else null })

        assertEquals(File("/data/xdg", "musicapp"), paths.dataDir)
    }

    @Test
    fun `linux ignores a blank or relative XDG_DATA_HOME`() {
        listOf("", "  ", "relative/dir").forEach { value ->
            val paths = AppPaths(os = "Linux", home = "/home/me", env = { if (it == "XDG_DATA_HOME") value else null })

            assertEquals(File("/home/me/.local/share", "musicapp"), paths.dataDir, "XDG_DATA_HOME='$value'")
        }
    }

    @Test
    fun `macOS is not mistaken for windows even though darwin contains win`() {
        assertEquals(
            File("/Users/me", "Library/Application Support/MusicApp"),
            AppPaths(os = "Mac OS X", home = "/Users/me", env = noEnv).dataDir,
        )
        assertEquals(
            File("/Users/me", "Library/Application Support/MusicApp"),
            AppPaths(os = "Darwin", home = "/Users/me", env = noEnv).dataDir,
        )
    }

    @Test
    fun `hub directory lives inside the data directory`() {
        val paths = AppPaths(os = "Linux", home = "/home/me", env = noEnv)

        assertEquals(File(paths.dataDir, "hub"), paths.hubDir)
    }

    @Test
    fun `on-device models and the AI engine's native library live inside the data directory`() {
        val paths = AppPaths(os = "Windows 11", home = "C:/Users/me", env = { null })
        assertEquals(File(paths.dataDir, "models"), paths.modelsDir)
        assertEquals(File(paths.dataDir, "native"), paths.nativeDir)
    }

    @Test
    fun `owner only helpers never leave secrets readable by others on POSIX`() {
        val root = Files.createTempDirectory("music-app-paths").toFile()
        try {
            val dir = File(root, "secrets").ensureOwnerOnlyDirectory()
            val file = File(dir, "secure_prefs.key")
            file.writeOwnerOnly(byteArrayOf(1, 2, 3))
            file.writeOwnerOnly(byteArrayOf(9, 9)) // overwrite keeps the permissions and truncates

            assertTrue(dir.isDirectory)
            assertEquals(listOf<Byte>(9, 9), file.readBytes().toList())
            val supportsPosix = Files.getFileAttributeView(file.toPath(), java.nio.file.attribute.PosixFileAttributeView::class.java) != null
            if (supportsPosix) {
                assertEquals(
                    setOf(PosixFilePermission.OWNER_READ, PosixFilePermission.OWNER_WRITE),
                    Files.getPosixFilePermissions(file.toPath()),
                )
                assertEquals(
                    setOf(PosixFilePermission.OWNER_READ, PosixFilePermission.OWNER_WRITE, PosixFilePermission.OWNER_EXECUTE),
                    Files.getPosixFilePermissions(dir.toPath()),
                )
            }
        } finally {
            root.deleteRecursively()
        }
    }
}
