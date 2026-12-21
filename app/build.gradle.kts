plugins {
    // AGP 9+ compiles Kotlin itself - org.jetbrains.kotlin.android is no longer applied.
    alias(libs.plugins.android.application)
    alias(libs.plugins.kotlin.compose)
    alias(libs.plugins.kotlin.serialization)
}

/** The Discord App ID, from DISCORD_APP_ID or gradle.properties' discordAppId (digits only, may be empty). */
val discordAppId: String = (System.getenv("DISCORD_APP_ID") ?: providers.gradleProperty("discordAppId").orNull ?: "")
    .trim().also { require(it.isEmpty() || it.all(Char::isDigit)) { "discordAppId must be the numeric Application ID" } }

/**
 * Discord's Social SDK for Android (discord_partner_sdk.aar), from DISCORD_SOCIAL_SDK_AAR or the
 * discordSocialSdkAar property. Absent by default: the app then builds without Discord on Android.
 */
val discordSdkAar: File? = (System.getenv("DISCORD_SOCIAL_SDK_AAR") ?: providers.gradleProperty("discordSocialSdkAar").orNull)
    ?.takeIf { it.isNotBlank() }?.let { rootProject.file(it) }
    ?.also { require(it.isFile) { "Discord Social SDK not found at $it" } }

android {
    namespace = "com.crazyman28.musicapp"
    compileSdk = 37

    defaultConfig {
        applicationId = "com.crazyman28.musicapp"
        minSdk = 26
        targetSdk = 37
        // CI run numbers only ever increase, so every published build gets a higher versionCode.
        versionCode = System.getenv("GITHUB_RUN_NUMBER")?.toIntOrNull() ?: 1
        versionName = providers.gradleProperty("appVersion").get()

        testInstrumentationRunner = "androidx.test.runner.AndroidJUnitRunner"

        // Phones only: the on-device AI engine ships ~25 MB of native code per ABI.
        ndk {
            abiFilters += listOf("arm64-v8a", "armeabi-v7a")
            // CI's emulator is x86_64; only its smoke-test build adds that ABI (-PextraAbi=x86_64).
            providers.gradleProperty("extraAbi").orNull?.let { abiFilters += it }
        }

        // Discord Rich Presence. The App ID is public (docs/discord-setup.md); the Social SDK is not
        // redistributable, so it is only compiled in when a build is given the SDK's .aar.
        buildConfigField("String", "DISCORD_APP_ID", "\"$discordAppId\"")
        buildConfigField("boolean", "DISCORD_SDK", (discordSdkAar != null).toString())
        manifestPlaceholders["discordAppId"] = discordAppId.ifEmpty { "0" }
        if (discordSdkAar != null) {
            externalNativeBuild { cmake { arguments += "-DANDROID_STL=c++_shared" } }
        }
    }

    buildTypes {
        release {
            isMinifyEnabled = true
            proguardFiles(
                getDefaultProguardFile("proguard-android-optimize.txt"),
                "proguard-rules.pro",
            )
        }
        debug {
            isMinifyEnabled = false
            applicationIdSuffix = ".debug"
        }
    }

    compileOptions {
        sourceCompatibility = JavaVersion.VERSION_17
        targetCompatibility = JavaVersion.VERSION_17
    }

    buildFeatures {
        compose = true
        buildConfig = true
        prefab = discordSdkAar != null
    }

    if (discordSdkAar != null) {
        externalNativeBuild { cmake { path = file("src/discordSdk/cpp/CMakeLists.txt") } }
    }

    // Robolectric tests (e.g. WorkerModuleTest) need merged resources/manifest.
    testOptions {
        unitTests.isIncludeAndroidResources = true
    }

    packaging {
        resources {
            excludes += "/META-INF/{AL2.0,LGPL2.1}"
        }
    }
}

// Discord's sign-in activity (and its discord-<APP_ID> redirect) is only declared when the SDK is in the build.
if (discordSdkAar != null) {
    androidComponents.onVariants { variant ->
        variant.sources.manifests.addStaticManifestFile("src/discordSdk/AndroidManifest.xml")
    }
}

// Robolectric's framework jar; see the Test task setup at the end of this file.
val robolectricAndroidAll: Configuration by configurations.creating

dependencies {
    implementation(project(":shared"))
    implementation(libs.koin.android)
    implementation(libs.koin.androidx.compose)
    implementation(libs.koin.androidx.workmanager)
    implementation(libs.koin.compose)
    implementation(libs.koin.compose.viewmodel)
    implementation(libs.androidx.core.ktx)
    implementation(libs.androidx.lifecycle.runtime.ktx)
    implementation(libs.androidx.lifecycle.viewmodel.compose)
    implementation(libs.androidx.lifecycle.runtime.compose)
    implementation(libs.androidx.activity.compose)
    implementation(libs.androidx.navigation.compose)

    implementation(platform(libs.androidx.compose.bom))
    implementation(libs.androidx.compose.ui)
    implementation(libs.androidx.compose.ui.graphics)
    implementation(libs.androidx.compose.ui.tooling.preview)
    implementation(libs.androidx.compose.material3)
    implementation(libs.androidx.compose.material.icons.extended)
    debugImplementation(libs.androidx.compose.ui.tooling)
    debugImplementation(libs.androidx.compose.ui.test.manifest)



    implementation(libs.androidx.work.runtime.ktx)

    implementation(libs.androidx.media3.exoplayer)
    implementation(libs.androidx.media3.session)
    implementation(libs.androidx.media3.common)

    implementation(libs.retrofit.core)
    implementation(libs.retrofit.converter.kotlinx.serialization)
    implementation(libs.okhttp.core)
    implementation(libs.okhttp.logging.interceptor)
    implementation(libs.kotlinx.serialization.json)
    implementation(libs.kotlinx.coroutines.android)


    implementation(libs.newpipe.extractor)

    implementation(libs.coil.compose)
    implementation(libs.coil.network.okhttp)

    // On-device LLM for offline AI discovery (models are downloaded at runtime, not bundled).
    implementation(libs.mediapipe.tasks.genai)

    // The Discord sign-in is kept Keystore-encrypted, like the API keys.
    implementation(libs.androidx.security.crypto)

    if (discordSdkAar != null) {
        implementation(files(discordSdkAar))
        // The SDK's sign-in opens a Custom Tab when the Discord app isn't installed.
        implementation(libs.androidx.browser)
    }

    testImplementation(libs.junit)
    testImplementation(libs.kotlinx.coroutines.test)
    testImplementation(libs.robolectric)
    testImplementation(libs.androidx.test.core)
    testImplementation(libs.androidx.work.testing)

    robolectricAndroidAll(libs.robolectric.android.all)

    androidTestImplementation(libs.androidx.test.ext.junit)
    androidTestImplementation(libs.androidx.espresso.core)
    androidTestImplementation(platform(libs.androidx.compose.bom))
    androidTestImplementation(libs.androidx.compose.ui.test.junit4)
    androidTestImplementation(libs.androidx.room.testing)
    androidTestImplementation(libs.kotlinx.coroutines.test)
}

// Robolectric's Android framework jar (SDK 35, the one the tests run on), fetched by Gradle - cached
// and retried like every other dependency - instead of by Robolectric over plain HTTP in the middle
// of a test run, where one failed download fails every Robolectric test.
tasks.withType<Test>().configureEach {
    val androidAll = robolectricAndroidAll
    inputs.files(androidAll).withPropertyName("robolectricAndroidAll").withNormalizer(ClasspathNormalizer::class)
    systemProperty("robolectric.offline", "true")
    jvmArgumentProviders += CommandLineArgumentProvider {
        listOf("-Drobolectric.dependency.dir=${androidAll.singleFile.parentFile.absolutePath}")
    }
}
