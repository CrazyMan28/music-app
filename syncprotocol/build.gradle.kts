import org.jetbrains.kotlin.gradle.dsl.JvmTarget

// The wire protocol shared by the sync hub (:relay) and the app's sync client (:shared). Plain
// Kotlin/JVM on purpose: it has to run on Android (via :shared's jvmCommonMain), on the desktop
// app and in the headless relay without dragging a server framework along.
plugins {
    alias(libs.plugins.kotlin.jvm)
    alias(libs.plugins.kotlin.serialization)
}

// Pin the bytecode level: the sandbox builds on JDK 21 but Android's D8 and CI use 17.
kotlin {
    compilerOptions {
        jvmTarget.set(JvmTarget.JVM_17)
    }
}

java {
    sourceCompatibility = JavaVersion.VERSION_17
    targetCompatibility = JavaVersion.VERSION_17
}

dependencies {
    api(libs.kotlinx.serialization.json)
    implementation(libs.zxing.core)

    testImplementation(kotlin("test"))
}
