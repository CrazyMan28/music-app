package com.crazyman28.musicapp.data.localai

import kotlin.math.roundToLong

/** Checks shared by every platform's model store, so a bad file is caught with a reason before an engine tries to load it. */
object ModelFiles {

    /**
     * Null when a finished download is the size the catalog promised (or the size is unknown, [expected] <= 0);
     * otherwise what to tell the user. A short file would only fail later as "couldn't load".
     */
    fun sizeProblem(name: String, actual: Long, expected: Long): String? =
        if (expected <= 0 || actual == expected) {
            null
        } else {
            "The $name download is incomplete (${formatBytes(actual)} of ${formatBytes(expected)}). Try downloading it again."
        }

    /** Null when [fileName] is a model [runtime] can load; otherwise why not and what to pick instead. */
    fun fileProblem(fileName: String, runtime: ModelRuntime): String? {
        val extension = fileName.substringAfterLast('.', "").lowercase()
        if (extension in runtime.extensions) return null
        return when {
            runtime == ModelRuntime.LLAMA_CPP && extension in ModelRuntime.MEDIAPIPE.extensions ->
                "That's a MediaPipe model for phones. On a computer, pick a GGUF model file (.gguf) - for example from huggingface.co."
            runtime == ModelRuntime.MEDIAPIPE && extension in ModelRuntime.LLAMA_CPP.extensions ->
                "GGUF models run in the computer app. On a phone, pick a MediaPipe model file (.task or .litertlm)."
            else -> "Pick a ${runtime.fileLabel} model file."
        }
    }

    /** A file name safe to store in the models folder: no path parts, no leading dots. */
    fun sanitizeFileName(name: String): String =
        name.replace(Regex("[^A-Za-z0-9._-]"), "_").trimStart('.').ifBlank { "model" }.take(120)
}

fun formatBytes(bytes: Long): String = when {
    bytes >= 1_000_000_000L -> {
        val tenths = (bytes / 100_000_000.0).roundToLong()
        "${tenths / 10}.${tenths % 10} GB"
    }
    bytes >= 1_000_000L -> "${bytes / 1_000_000L} MB"
    bytes >= 1_000L -> "${bytes / 1_000L} KB"
    else -> "$bytes B"
}
