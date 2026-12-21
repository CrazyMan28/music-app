import org.jetbrains.compose.desktop.application.dsl.TargetFormat

plugins {
    alias(libs.plugins.kotlin.jvm)
    alias(libs.plugins.compose.multiplatform)
    alias(libs.plugins.kotlin.compose)
}

kotlin {
    // Keep the jvmMain/jvmTest layout used by the Windows port while using the Kotlin JVM plugin
    // (which defaults to src/main and src/test only).
    sourceSets {
        named("main") {
            kotlin.srcDir("src/jvmMain/kotlin")
        }
        named("test") {
            kotlin.srcDir("src/jvmTest/kotlin")
        }
    }
}

// The embedded hub only speaks HTTP/1.1 over TLS; Ktor's Netty engine would otherwise ship HTTP/3 (QUIC)
// with a native library for every OS (see :relay).
configurations.configureEach {
    exclude(group = "io.netty", module = "netty-codec-native-quic")
    exclude(group = "io.netty", module = "netty-codec-classes-quic")
    exclude(group = "io.netty", module = "netty-codec-http3")
}

dependencies {
    implementation(project(":shared"))
    // "Host sync on this computer" runs the same hub the standalone relay does.
    implementation(project(":relay"))
    implementation(compose.desktop.currentOs)
    // The host section of the Sync screen is drawn with the same components as the shared screens.
    implementation(compose.foundation)
    implementation(compose.material3)
    implementation(compose.materialIconsExtended)
    implementation(libs.koin.core)
    implementation(libs.koin.compose)
    implementation(libs.koin.compose.viewmodel)
    implementation(libs.kotlinx.coroutines.swing)
    implementation(libs.okhttp.core)
    // Windows media overlay (SMTC), media-key hook and audio-session watching go through Win32/WinRT.
    implementation(libs.jna.jpms)
    implementation(libs.jna.platform.jpms)
    // MPRIS on Linux: media keys, the GNOME/KDE media widget and "another player started".
    implementation(libs.dbus.java.core)
    implementation(libs.dbus.java.transport.native.unixsocket)
    // Shell32 for the Windows taskbar identity (WindowsIdentity.kt). vlcj in :shared already ships
    // these exact artifacts at runtime; declaring them puts the API on the compile classpath.
    implementation("net.java.dev.jna:jna-jpms:5.16.0")
    implementation("net.java.dev.jna:jna-platform-jpms:5.16.0")

    testImplementation(kotlin("test"))
    // Semantics-level tests of the desktop shell (sidebar, player bar, mini player, drop overlay).
    testImplementation(compose.desktop.uiTestJUnit4)
    testImplementation(libs.kotlinx.coroutines.test)
    // Decodes the QR code the app draws, to prove a phone could scan it.
    testImplementation(libs.zxing.core)
    // shared keeps NewPipeExtractor as implementation; tests that exercise JS decryption need it.
    testImplementation(libs.newpipe.extractor)
}

val isWindowsHost = System.getProperty("os.name").startsWith("Windows", ignoreCase = true)

compose.desktop {
    application {
        mainClass = "com.crazyman28.musicapp.desktop.MainKt"

        nativeDistributions {
            // Compose only registers the formats the build host can produce, so this list is safe
            // to share: Windows builds the MSI/EXE and Linux builds the .deb. There is deliberately
            // no TargetFormat.Rpm: jpackage's RPM can't declare dependencies, so the RPM is built by
            // the packageReleaseRpm task below from packaging/linux/musicapp.spec instead.
            targetFormats(TargetFormat.Msi, TargetFormat.Exe, TargetFormat.Deb)
            // Also the launcher's file name: MusicApp.exe on Windows, bin/MusicApp on Linux.
            packageName = "MusicApp"
            packageVersion = providers.gradleProperty("appVersion").get()
            vendor = "CrazyMan28"
            copyright = "Copyright (c) CrazyMan28"
            // jpackage writes the description into MusicApp.exe's FileDescription, and that is the
            // name Task Manager, the taskbar's jump list and "Open with" show for the process. So on
            // Windows it is just the app name; elsewhere it is the package summary.
            description = if (isWindowsHost) "MusicApp" else "Describe a song and MusicApp finds, downloads and plays it"
            // jlink only ships modules it can prove are needed. NewPipeExtractor runs YouTube
            // signature/nsig decryption through Mozilla Rhino, which needs jdk.dynalink at
            // runtime - without it, some songs fail with NoClassDefFoundError while others
            // (no cipher) still download. Keep this list in sync with:
            //   ./gradlew :desktopApp:suggestRuntimeModules
            modules(
                "java.instrument",
                "java.logging",
                "java.management",
                "java.naming",
                "java.net.http",
                "java.prefs",
                "java.scripting",
                // Elliptic-curve TLS (ECDHE/ECDSA) lives in its own module before JDK 22. Without it
                // HTTPS to servers that only offer EC suites fails, and so does the sync hub's
                // self-signed ECDSA certificate.
                "jdk.crypto.ec",
                "jdk.dynalink",
                // Named by suggestRuntimeModules once the sync hub (Ktor/Netty) is on the classpath.
                "jdk.jfr",
                // Total RAM for the Models screen's "may be too big for this computer" hint
                // (com.sun.management); without it the hint is simply left out.
                "jdk.management",
                // dbus-java reads the user id for D-Bus authentication from
                // com.sun.security.auth.module.UnixSystem. Without this module the packaged app has
                // no MPRIS, so Linux media keys and desktop media widgets do nothing.
                "jdk.security.auth",
                "jdk.unsupported",
            )
            windows {
                // Embedded in MusicApp.exe (window, taskbar, Explorer), the installers and the Start
                // menu/desktop shortcuts. Regenerate with packaging/icons/generate-icons.py.
                iconFile.set(layout.projectDirectory.file("packaging/icons/MusicApp.ico"))
                menuGroup = "MusicApp"
                shortcut = true
                dirChooser = true
                perUserInstall = true
                console = false
                // Never change: it is how the MSI recognises (and upgrades) an existing install.
                upgradeUuid = "8f2b6b2e-6c1a-4e7a-9c3a-2a1e6f7d9b10"
            }
            linux {
                // Lands in the app image as lib/MusicApp.png; the menu entries point at it.
                iconFile.set(layout.projectDirectory.file("packaging/icons/MusicApp.png"))
                // Debian package names must be lowercase.
                packageName = "musicapp"
                // jpackage renders this as "Maintainer: <vendor> <debMaintainer>", so it is the bare address.
                debMaintainer = "crazyman28@users.noreply.github.com"
                menuGroup = "Audio;Music"
                appCategory = "sound"
                shortcut = true
            }
            appResourcesRootDir.set(layout.projectDirectory.dir("app-resources"))
        }

        // The full shared desktop dependency graph contains Compose and JVM libraries whose
        // release-only ProGuard analysis reports unresolved program members. Keep the packaged
        // app un-obfuscated until a complete desktop keep-rule set is maintained.
        buildTypes.release.proguard {
            isEnabled = false
        }
    }
}

// ---- Linux packaging -------------------------------------------------------------------------
// Both tasks only run on a Linux host; scripts live in packaging/linux so they can also be run by
// hand against a built package.
val isLinuxHost = System.getProperty("os.name").contains("linux", ignoreCase = true)
val linuxPackaging = layout.projectDirectory.dir("packaging/linux")
val releaseBinaries = layout.buildDirectory.dir("compose/binaries/main-release")

// jpackage computes the .deb Depends from the build host's library packages (Ubuntu 24.04 asks for
// t64-suffixed names Debian 12 doesn't have) and can't add VLC. See the script for the details.
val patchDebDepends = tasks.register<Exec>("patchDebDepends") {
    group = "distribution"
    description = "Makes the .deb's Depends portable across Debian/Ubuntu releases and adds VLC."
    onlyIf { isLinuxHost }
    commandLine(
        "bash",
        linuxPackaging.file("patch-deb-depends.sh").asFile.path,
        releaseBinaries.get().dir("deb").asFile.path,
    )
}
tasks.matching { it.name == "packageReleaseDeb" }.configureEach { finalizedBy(patchDebDepends) }

// The Fedora/RHEL package. Needs rpmbuild (Fedora: rpm-build, Ubuntu CI: rpm).
tasks.register<Exec>("packageReleaseRpm") {
    group = "distribution"
    description = "Builds the Fedora/RHEL .rpm from the release app image."
    dependsOn("createReleaseDistributable")
    onlyIf { isLinuxHost }
    val appImage = releaseBinaries.get().dir("app/MusicApp")
    val outputDir = releaseBinaries.get().dir("rpm")
    val version = providers.gradleProperty("appVersion")
    inputs.dir(linuxPackaging)
    inputs.property("version", version)
    outputs.dir(outputDir)
    doFirst { outputDir.asFile.deleteRecursively() }
    commandLine(
        "bash",
        linuxPackaging.file("build-rpm.sh").asFile.path,
        appImage.asFile.path,
        version.get(),
        outputDir.asFile.path,
    )
}
