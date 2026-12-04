package com.crazyman28.musicapp.util

import java.io.File

/** The fields of /etc/os-release that tell us which package manager the user has. */
class LinuxOsRelease(private val fields: Map<String, String>) {
    private val families: Set<String> =
        (listOfNotNull(fields["ID"]) + fields["ID_LIKE"].orEmpty().split(' ')).filter { it.isNotBlank() }.toSet()

    /** The command that installs VLC on this distribution, or null when we can't tell. */
    fun vlcInstallHint(): String? = when {
        // VLC is not in Fedora's own repositories; it lives in RPM Fusion.
        "fedora" in families || "rhel" in families ->
            "enable RPM Fusion (rpmfusion.org/Configuration), then run: sudo dnf install vlc"
        "debian" in families || "ubuntu" in families -> "run: sudo apt install vlc"
        "arch" in families -> "run: sudo pacman -S vlc"
        "suse" in families || "opensuse" in families -> "run: sudo zypper install vlc"
        else -> null
    }

    companion object {
        fun read(file: File = File("/etc/os-release")): LinuxOsRelease = LinuxOsRelease(
            runCatching { parse(file.readLines()) }.getOrDefault(emptyMap()),
        )

        /** os-release is shell-style KEY=value, with the value optionally quoted. */
        internal fun parse(lines: List<String>): Map<String, String> = lines
            .map { it.trim() }
            .filter { it.isNotEmpty() && !it.startsWith("#") && '=' in it }
            .associate { line ->
                line.substringBefore('=').trim() to line.substringAfter('=').trim().removeSurrounding("\"").removeSurrounding("'")
            }
    }
}
