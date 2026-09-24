import org.jetbrains.compose.desktop.application.dsl.TargetFormat

plugins {
    alias(libs.plugins.kotlin.jvm)
    alias(libs.plugins.compose.multiplatform)
    alias(libs.plugins.kotlin.compose)
}

dependencies {
    implementation(project(":shared"))
    implementation(compose.desktop.currentOs)
    implementation(libs.koin.core)
    implementation(libs.koin.compose)
    implementation(libs.koin.compose.viewmodel)
    implementation(libs.kotlinx.coroutines.swing)
    implementation(libs.okhttp.core)
}

compose.desktop {
    application {
        mainClass = "com.crazyman28.musicapp.desktop.MainKt"

        nativeDistributions {
            targetFormats(TargetFormat.Msi, TargetFormat.Exe)
            packageName = "MusicApp"
            packageVersion = "0.1.2"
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
