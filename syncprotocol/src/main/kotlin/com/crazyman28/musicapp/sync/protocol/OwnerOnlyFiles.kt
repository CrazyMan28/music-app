package com.crazyman28.musicapp.sync.protocol

import java.io.File
import java.nio.file.Files
import java.nio.file.StandardOpenOption
import java.nio.file.attribute.PosixFilePermission
import java.nio.file.attribute.PosixFilePermissions

/** Files holding the hub's private key and secrets must not be readable by other users. */
object OwnerOnlyFiles {
    /** Creates [directory] (and parents) when missing; on POSIX new directories are 0700. */
    fun createDirectory(directory: File): File = directory.apply {
        if (!isDirectory) {
            runCatching {
                Files.createDirectories(
                    toPath(),
                    PosixFilePermissions.asFileAttribute(PosixFilePermissions.fromString("rwx------")),
                )
            }.onFailure { mkdirs() } // Windows has no POSIX attributes.
        }
    }

    /**
     * Writes [bytes] so the file is never world-readable, not even briefly: on POSIX it is created
     * with 0600 before any data goes in. Elsewhere it falls back to a plain write.
     */
    fun write(file: File, bytes: ByteArray) {
        val path = file.toPath()
        file.parentFile?.let(::createDirectory)
        try {
            if (!Files.exists(path)) {
                Files.createFile(
                    path,
                    PosixFilePermissions.asFileAttribute(setOf(PosixFilePermission.OWNER_READ, PosixFilePermission.OWNER_WRITE)),
                )
            }
            Files.write(path, bytes, StandardOpenOption.TRUNCATE_EXISTING, StandardOpenOption.WRITE)
        } catch (_: UnsupportedOperationException) {
            file.writeBytes(bytes)
        }
    }
}
