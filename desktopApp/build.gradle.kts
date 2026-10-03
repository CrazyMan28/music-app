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

dependencies {
    implementation(project(":shared"))
    implementation(compose.desktop.currentOs)
    implementation(libs.koin.core)
    implementation(libs.koin.compose)
    implementation(libs.koin.compose.viewmodel)
    implementation(libs.kotlinx.coroutines.swing)
    implementation(libs.okhttp.core)

    testImplementation(kotlin("test"))
    // shared keeps NewPipeExtractor as implementation; tests that exercise JS decryption need it.
    testImplementation(libs.newpipe.extractor)
}

compose.desktop {
    application {
        mainClass = "com.crazyman28.musicapp.desktop.MainKt"

        nativeDistributions {
            targetFormats(TargetFormat.Msi, TargetFormat.Exe)
            packageName = "MusicApp"
            packageVersion = providers.gradleProperty("appVersion").get()
            // jlink only ships modules it can prove are needed. NewPipeExtractor runs YouTube
            // signature/nsig decryption through Mozilla Rhino, which needs jdk.dynalink at
            // runtime - without it, some songs fail with NoClassDefFoundError while others
            // (no cipher) still download. Keep this list in sync with:
            //   ./gradlew :desktopApp:suggestRuntimeModules
            modules(
                "java.instrument",
                "java.management",
                "java.net.http",
                "java.prefs",
                "java.scripting",
                "jdk.dynalink",
                "jdk.unsupported",
            )
            windows {
                menuGroup = "MusicApp"
                shortcut = true
                perUserInstall = true
                upgradeUuid = "8f2b6b2e-6c1a-4e7a-9c3a-2a1e6f7d9b10"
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
