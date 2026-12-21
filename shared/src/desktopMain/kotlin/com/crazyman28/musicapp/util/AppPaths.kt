package com.crazyman28.musicapp.util

import java.io.File
import java.nio.file.Files
import java.nio.file.StandardOpenOption
import java.nio.file.attribute.PosixFilePermission
import java.nio.file.attribute.PosixFilePermissions

/**
 * Where the desktop app keeps its data.
 *
 * Windows keeps its historical `~/AppData/Local/MusicApp` so existing installs keep their library.
 * Linux follows the XDG base directory spec (`$XDG_DATA_HOME/musicapp`, default
 * `~/.local/share/musicapp`) and macOS uses `~/Library/Application Support/MusicApp`.
 *
 * This class only computes paths and never touches the file system, so callers create the
 * directories they need. The OS, home and environment are parameters so tests can cover every
 * platform from any host.
 */
class AppPaths(
    os: String = System.getProperty("os.name").orEmpty(),
    home: String = System.getProperty("user.home").orEmpty(),
    env: (String) -> String? = System::getenv,
) {
    val dataDir: File = when (OsFamily.of(os)) {
        OsFamily.MAC -> File(home, "Library/Application Support/MusicApp")
        OsFamily.WINDOWS -> File(home, "AppData/Local/MusicApp")
        OsFamily.LINUX -> {
            // The XDG spec says to ignore a relative XDG_DATA_HOME.
            val xdgDataHome = env("XDG_DATA_HOME")?.takeIf { it.isNotBlank() && File(it).isAbsolute }
            File(xdgDataHome ?: File(home, ".local/share").path, "musicapp")
        }
    }

    val dbFile: File get() = File(dataDir, "music-app.db")
    val musicDir: File get() = File(dataDir, "music")
    val secretsDir: File get() = File(dataDir, "secrets")

    /** Home of the sync hub's identity, database and blobs when this computer hosts sync. */
    val hubDir: File get() = File(dataDir, "hub")

    /** Downloaded and imported GGUF models for the built-in on-device AI. */
    val modelsDir: File get() = File(dataDir, "models")

    /** Where llama.cpp's native library is unpacked: the system temp folder may forbid running code. */
    val nativeDir: File get() = File(dataDir, "native")

    /** Creates the data directory (owner-only on POSIX) and returns it. */
    fun createDataDir(): File = dataDir.ensureOwnerOnlyDirectory()

    fun createMusicDir(): File {
        createDataDir()
        return musicDir.apply { mkdirs() }
    }

    fun createHubDir(): File {
        createDataDir()
        return hubDir.ensureOwnerOnlyDirectory()
    }

    fun createModelsDir(): File {
        createDataDir()
        return modelsDir.apply { mkdirs() }
    }

    fun createNativeDir(): File {
        createDataDir()
        return nativeDir.ensureOwnerOnlyDirectory()
    }

    fun createSecretsDir(): File {
        createDataDir()
        return secretsDir.ensureOwnerOnlyDirectory()
    }

    companion object {
        val default: AppPaths by lazy { AppPaths() }
    }
}

/** The desktop OS families the app distinguishes; any other Unix is treated like Linux. */
enum class OsFamily {
    WINDOWS,
    MAC,
    LINUX,
    ;

    companion object {
        fun of(osName: String = System.getProperty("os.name").orEmpty()): OsFamily = when {
            // Check macOS first: "darwin" contains "win".
            osName.contains("mac", ignoreCase = true) || osName.contains("darwin", ignoreCase = true) -> MAC
            osName.contains("win", ignoreCase = true) -> WINDOWS
            else -> LINUX
        }
    }
}

/** Creates [this] (and parents) when missing, restricting new POSIX directories to the owner. */
internal fun File.ensureOwnerOnlyDirectory(): File = apply {
    if (!isDirectory) {
        runCatching {
            Files.createDirectories(
                toPath(),
                PosixFilePermissions.asFileAttribute(PosixFilePermissions.fromString("rwx------")),
            )
        }.onFailure { mkdirs() } // Windows: no POSIX attributes, plain mkdirs.
    }
}

/**
 * Writes [bytes] so the file is never world-readable, not even briefly: on POSIX it is created
 * with 0600 before any data goes in. Elsewhere it falls back to a plain write.
 */
internal fun File.writeOwnerOnly(bytes: ByteArray) {
    val path = toPath()
    parentFile?.mkdirs()
    try {
        if (!Files.exists(path)) {
            Files.createFile(
                path,
                PosixFilePermissions.asFileAttribute(
                    setOf(PosixFilePermission.OWNER_READ, PosixFilePermission.OWNER_WRITE),
                ),
            )
        }
        Files.write(path, bytes, StandardOpenOption.TRUNCATE_EXISTING, StandardOpenOption.WRITE)
    } catch (_: UnsupportedOperationException) {
        writeBytes(bytes)
    }
}
