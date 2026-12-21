package com.crazyman28.musicapp.data.localimport

import java.io.File

/** The audio files found in what the user dropped, and how many other files were passed over. */
data class CollectedAudio(val audio: List<File>, val skipped: Int)

/** Which dropped files are songs, and what to call them. */
object LocalAudioFiles {
    /**
     * Extensions libVLC plays and the sync blob name accepts (2-5 lowercase letters/digits), so an
     * imported song can also sync to the user's other devices.
     */
    val EXTENSIONS: Set<String> = setOf("mp3", "m4a", "aac", "flac", "ogg", "oga", "opus", "wav", "wma", "aiff", "aif", "alac", "ape", "mka", "webm")

    /** Deep enough for any real music folder, shallow enough to stop a symlink loop. */
    private const val MAX_DEPTH = 16

    fun isAudio(file: File): Boolean = file.extension.lowercase() in EXTENSIONS

    /**
     * Expands dropped files and folders into the audio files inside them, recursively, in a stable
     * order and without duplicates (the same file dropped twice, or a file and its folder). Hidden
     * files and folders (".git", "._Song.mp3" macOS resource forks) are passed over.
     */
    fun collect(dropped: List<File>): CollectedAudio {
        val found = LinkedHashSet<File>()
        var skipped = 0

        fun visit(file: File, depth: Int) {
            if (file.name.startsWith(".")) return
            when {
                file.isDirectory -> if (depth < MAX_DEPTH) {
                    file.listFiles()
                        ?.sortedWith(compareBy<File> { it.isDirectory }.thenBy { it.name.lowercase() })
                        ?.forEach { visit(it, depth + 1) }
                }
                file.isFile -> if (isAudio(file)) found += file.canonicalFile else skipped++
            }
        }
        dropped.forEach { visit(it, 0) }
        return CollectedAudio(found.toList(), skipped)
    }

    private val TRACK_NUMBER = Regex("""^\d{1,3}\s*(?:[-.)_]\s*|\s+)""")

    /**
     * Title and artist from a file name, for files without tags we can read: "Artist - Title.mp3",
     * with leading track numbers ("01 - ", "01. ") removed. Artist is blank when the name has none.
     */
    fun titleAndArtist(file: File): Pair<String, String> {
        val base = file.nameWithoutExtension.trim()
        val withoutNumber = base.replaceFirst(TRACK_NUMBER, "").trim().ifEmpty { base }
        val parts = withoutNumber.split(" - ", limit = 2).map { it.trim() }
        return if (parts.size == 2 && parts.all { it.isNotEmpty() }) parts[1] to parts[0] else withoutNumber to ""
    }
}
