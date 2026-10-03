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

// `musicapp-relay version` reads this, so the relay reports the same version as the apps.
tasks.jar {
    manifest {
        attributes(
            "Implementation-Title" to "musicapp-relay",
            "Implementation-Version" to providers.gradleProperty("appVersion").get(),
        )
    }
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
