import org.jetbrains.kotlin.gradle.dsl.JvmTarget

// The sync hub: a small HTTPS server that stores the library's records and audio files and pairs
// devices. It runs standalone (the headless relay for a VM or home server) and embedded in the
// desktop app ("host sync on this computer"), with identical behaviour in both. Plain JVM so it
// never reaches the Android app: :shared must not depend on this module.
plugins {
    alias(libs.plugins.kotlin.jvm)
    alias(libs.plugins.kotlin.serialization)
    application
}

kotlin {
    compilerOptions {
        jvmTarget.set(JvmTarget.JVM_17)
    }
}

java {
    sourceCompatibility = JavaVersion.VERSION_17
    targetCompatibility = JavaVersion.VERSION_17
}

application {
    mainClass.set("com.crazyman28.musicapp.relay.MainKt")
    applicationName = "musicapp-relay"
}

// The release asset is musicapp-relay-<appVersion>.tar.gz, extracting to a musicapp-relay-<appVersion>/ directory.
version = providers.gradleProperty("appVersion").get()

// The service file, the settings template and the management wrapper travel inside the tarball, so install.sh
// installs exactly the files of the build it downloaded.
distributions {
    main {
        contents {
            from("packaging") { into("share") }
        }
    }
}

tasks.distTar {
    compression = Compression.GZIP
    archiveExtension.set("tar.gz")
}

// `musicapp-relay version` reads this, so the relay reports the same version as the apps.
tasks.jar {
    manifest {
        attributes(
            "Implementation-Title" to "musicapp-relay",
            "Implementation-Version" to providers.gradleProperty("appVersion").get(),
        )
    }
}

// Ktor's Netty engine drags in HTTP/3 (QUIC) with a native library for every OS: 14 MB the hub never
// uses, because it speaks HTTP/1.1 over TLS only (see HubServer). Everything that depends on this module
// (the standalone relay and the desktop app) is covered by excluding them here and in :desktopApp.
configurations.configureEach {
    exclude(group = "io.netty", module = "netty-codec-native-quic")
    exclude(group = "io.netty", module = "netty-codec-classes-quic")
    exclude(group = "io.netty", module = "netty-codec-http3")
}

dependencies {
    api(project(":syncprotocol"))

    implementation(libs.ktor.server.core)
    implementation(libs.ktor.server.netty)
    implementation(libs.ktor.server.status.pages)
    implementation(libs.ktor.server.partial.content)
    implementation(libs.ktor.server.auto.head.response)
    implementation(libs.androidx.sqlite.bundled)
    implementation(libs.kotlinx.coroutines.core)
    runtimeOnly(libs.slf4j.simple)

    testImplementation(kotlin("test"))
}
