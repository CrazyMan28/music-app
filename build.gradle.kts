plugins {
    // AGP 9+ compiles Kotlin itself - org.jetbrains.kotlin.android is no longer applied
    // (applying it is now a hard error: https://kotl.in/gradle/agp-built-in-kotlin).
    alias(libs.plugins.android.application) apply false
    alias(libs.plugins.android.kotlin.multiplatform.library) apply false
    alias(libs.plugins.kotlin.multiplatform) apply false
    alias(libs.plugins.compose.multiplatform) apply false
    alias(libs.plugins.kotlin.jvm) apply false
    alias(libs.plugins.kotlin.compose) apply false
    alias(libs.plugins.kotlin.serialization) apply false
    alias(libs.plugins.ksp) apply false
}
