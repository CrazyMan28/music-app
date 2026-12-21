# JNI bridge between MusicApp and Discord's Social SDK. Only built when the build is given the SDK's
# .aar (see app/build.gradle.kts, docs/discord-setup.md); its headers and libraries come from the
# .aar's Prefab package.
cmake_minimum_required(VERSION 3.22.1)
project(musicapp_discord LANGUAGES CXX)

set(CMAKE_CXX_STANDARD 17)
set(CMAKE_CXX_STANDARD_REQUIRED ON)

# The plain SDK build's Prefab package is discord_partner_sdk; the Krisp (noise filter) build's
# is discord_partner_sdk_krisp. .github/scripts/fetch-discord-sdk.sh prefers the plain one.
find_package(discord_partner_sdk CONFIG QUIET)
if(TARGET discord_partner_sdk::discord_partner_sdk)
  set(DISCORD_SDK_TARGET discord_partner_sdk::discord_partner_sdk)
else()
  find_package(discord_partner_sdk_krisp REQUIRED CONFIG)
  set(DISCORD_SDK_TARGET discord_partner_sdk_krisp::discord_partner_sdk_krisp)
endif()

add_library(musicapp_discord SHARED discord_bridge.cpp)
target_link_libraries(musicapp_discord ${DISCORD_SDK_TARGET} log)
