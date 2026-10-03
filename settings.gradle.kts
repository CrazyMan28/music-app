pluginManagement {
    repositories {
        google()
        mavenCentral()
        gradlePluginPortal()
    }
}

dependencyResolutionManagement {
    repositoriesMode.set(RepositoriesMode.FAIL_ON_PROJECT_REPOS)
    repositories {
        google()
        mavenCentral()
        maven("https://jitpack.io") // NewPipeExtractor
    }
}

rootProject.name = "MusicApp"
include(":app")
include(":shared")
include(":desktopApp")
include(":syncprotocol")
include(":relay")
