plugins {
    alias(libs.plugins.kotlin.multiplatform)
    alias(libs.plugins.android.kotlin.multiplatform.library)
    alias(libs.plugins.kotlin.serialization)
    alias(libs.plugins.compose.multiplatform)
    alias(libs.plugins.kotlin.compose)
    alias(libs.plugins.ksp)
}

// Desktop has no PackageManager to read a version from, so the single appVersion in
// gradle.properties is baked into a generated BuildVersion for the desktop source set.
// The Discord App ID is public (it is in every presence update), so it lives in gradle.properties;
// DISCORD_APP_ID in the environment overrides it, e.g. for a fork's own Discord application.
val discordAppId: Provider<String> = providers.environmentVariable("DISCORD_APP_ID")
    .orElse(providers.gradleProperty("discordAppId"))
    .orElse("")
    .map { id -> id.trim().also { require(it.isEmpty() || it.all(Char::isDigit)) { "discordAppId must be the numeric Application ID, got '$it'" } } }

val generateBuildVersion = tasks.register("generateBuildVersion") {
    val appVersion = providers.gradleProperty("appVersion")
    val appId = discordAppId
    val outputDir = layout.buildDirectory.dir("generated/buildVersion/desktopMain")
    inputs.property("appVersion", appVersion)
    inputs.property("discordAppId", appId)
    outputs.dir(outputDir)
    doLast {
        val file = outputDir.get().asFile.resolve("com/crazyman28/musicapp/util/BuildVersion.kt")
        file.parentFile.mkdirs()
        file.writeText(
            """
            package com.crazyman28.musicapp.util

            internal object BuildVersion {
                const val NAME = "${appVersion.get()}"

                /** Empty when the build had no Discord App ID: presence then reports "not configured". */
                const val DISCORD_APP_ID = "${appId.get()}"
            }
            """.trimIndent() + "\n",
        )
    }
}

kotlin {
    android {
        namespace = "com.crazyman28.musicapp.shared"
        compileSdk = 37
        minSdk = 26
    }

    jvm("desktop")

    sourceSets {
        commonMain.dependencies {
            implementation(libs.kotlinx.serialization.json)
            api(libs.androidx.room.runtime)
            api(libs.androidx.sqlite.bundled)
            implementation(compose.foundation)
            implementation(compose.material3)
            implementation(compose.materialIconsExtended)
            implementation(compose.components.resources)
            implementation(libs.androidx.lifecycle.viewmodel.compose)
            implementation(libs.androidx.lifecycle.runtime.compose)
            implementation(libs.androidx.navigation.compose)
            implementation(libs.koin.compose)
            implementation(libs.koin.compose.viewmodel)
            implementation(libs.coil.compose)
            implementation(libs.coil.network.okhttp)
        }
        commonTest.dependencies {
            implementation(kotlin("test"))
        }

        // Code that's plain-JVM (needs OkHttp/Ktor's OkHttp engine, or NewPipeExtractor, which
        // isn't a KMP artifact) but identical on Android and desktop - shared by both without
        // expect/actual since both targets are JVM.
        val jvmCommonMain by creating {
            dependsOn(commonMain.get())
            dependencies {
                // The sync wire protocol (records, pairing link, certificate pinning). Plain JVM, so
                // it is shared by Android and desktop. The hub itself (:relay) must NOT be a
                // dependency here: it would put a server framework in the Android app.
                implementation(project(":syncprotocol"))
                implementation(libs.ktor.client.core)
                implementation(libs.ktor.client.okhttp)
                implementation(libs.ktor.client.content.negotiation)
                implementation(libs.ktor.serialization.kotlinx.json)
                implementation(libs.newpipe.extractor)
                implementation(libs.okhttp.core)
                implementation(libs.okhttp.logging.interceptor)
            }
        }
        androidMain.get().dependsOn(jvmCommonMain)
        getByName("desktopMain") {
            dependsOn(jvmCommonMain)
            kotlin.srcDir(generateBuildVersion)
            dependencies {
                implementation(libs.vlcj)
                // Built-in on-device AI: llama.cpp with Windows x64 and Linux x64 CPU natives in the jar.
                implementation(libs.java.llama.cpp)
            }
        }
        getByName("desktopTest") {
            dependencies {
                // MigrationTestHelper: runs the real AutoMigrations against the exported schemas.
                implementation(libs.androidx.room.testing)
                // The end-to-end sync tests run two real clients against a real hub.
                implementation(project(":relay"))
                implementation(libs.kotlinx.coroutines.test)
                // Fake HTTP server for the AI client's per-provider request tests.
                implementation(libs.ktor.client.mock)
            }
        }

        androidMain.dependencies {
            implementation(libs.androidx.security.crypto)
            // Scans the pairing QR code with Google's code scanner: no camera permission, no camera code here.
            implementation(libs.play.services.code.scanner)
            implementation(libs.androidx.media3.exoplayer)
            implementation(libs.androidx.media3.session)
            implementation(libs.androidx.media3.common)
            implementation(libs.androidx.work.runtime.ktx)
            implementation(libs.koin.android)
            implementation(libs.koin.androidx.workmanager)
            implementation(libs.mediapipe.tasks.genai)
        }
    }
}

dependencies {
    add("kspAndroid", libs.androidx.room.compiler)
    add("kspDesktop", libs.androidx.room.compiler)
}

ksp {
    arg("room.schemaLocation", "$projectDir/schemas")
}
