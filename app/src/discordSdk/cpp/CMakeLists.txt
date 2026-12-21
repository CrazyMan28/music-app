# JNI bridge between MusicApp and Discord's Social SDK. Only built when the build is given the SDK's
# .aar (see app/build.gradle.kts, docs/discord-setup.md); its headers and libraries come from the
# .aar's Prefab package.
cmake_minimum_required(VERSION 3.22.1)
project(musicapp_discord LANGUAGES CXX)

set(CMAKE_CXX_STANDARD 17)
set(CMAKE_CXX_STANDARD_REQUIRED ON)

find_package(discord_partner_sdk REQUIRED CONFIG)

add_library(musicapp_discord SHARED discord_bridge.cpp)
target_link_libraries(musicapp_discord discord_partner_sdk::discord_partner_sdk log)
