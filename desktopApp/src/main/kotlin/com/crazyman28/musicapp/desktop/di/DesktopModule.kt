package com.crazyman28.musicapp.desktop.di

import com.crazyman28.musicapp.presence.DiscordPresenceController
import com.crazyman28.musicapp.presence.DiscordPresenceTransport
import com.crazyman28.musicapp.presence.desktopDiscordTransport
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import com.crazyman28.musicapp.data.ai.DesktopOnDeviceAiEngine
import com.crazyman28.musicapp.data.ai.OnDeviceAiEngine
import com.crazyman28.musicapp.data.ai.SongAi
import com.crazyman28.musicapp.data.ai.totalRamGb
import com.crazyman28.musicapp.data.aichat.LibraryChatAssistant
import com.crazyman28.musicapp.data.aichat.LibraryChatToolExecutor
import com.crazyman28.musicapp.data.backup.BackupRepository
import com.crazyman28.musicapp.data.db.AppDatabase
import com.crazyman28.musicapp.data.db.buildAppDatabase
import com.crazyman28.musicapp.data.localai.DesktopLocalModelStore
import com.crazyman28.musicapp.data.localai.LlamaCppBackend
import com.crazyman28.musicapp.data.localai.LocalModelStore
import com.crazyman28.musicapp.data.localimport.LocalLibraryImporter
import com.crazyman28.musicapp.data.mistral.MistralClient
import com.crazyman28.musicapp.data.mistral.MistralClientImpl
import com.crazyman28.musicapp.data.network.AppHttpClient
import com.crazyman28.musicapp.data.newpipe.NewPipeSearchSource
import com.crazyman28.musicapp.data.newpipe.NewPipeStreamResolver
import com.crazyman28.musicapp.data.repository.ChatRepository
import com.crazyman28.musicapp.data.repository.DesktopDownloadRepository
import com.crazyman28.musicapp.data.repository.DownloadRepository
import com.crazyman28.musicapp.data.repository.LabelRepository
import com.crazyman28.musicapp.data.repository.PlaylistRepository
import com.crazyman28.musicapp.data.repository.SongSearchRepository
import com.crazyman28.musicapp.data.repository.SongSearchRepositoryImpl
import com.crazyman28.musicapp.data.settings.AppPreferences
import com.crazyman28.musicapp.data.settings.DesktopKeyValueStore
import com.crazyman28.musicapp.data.settings.DesktopSecurePrefs
import com.crazyman28.musicapp.data.settings.KeyValueStore
import com.crazyman28.musicapp.data.settings.SecurePrefs
import com.crazyman28.musicapp.di.SyncScope
import com.crazyman28.musicapp.di.syncModule
import com.crazyman28.musicapp.data.spotify.DesktopSpotifyImportRepository
import com.crazyman28.musicapp.data.spotify.SpotifyImportRepository
import com.crazyman28.musicapp.data.youtube.YouTubeSearchRepository
import com.crazyman28.musicapp.data.youtube.YouTubeSearchRepositoryImpl
import com.crazyman28.musicapp.playback.DesktopPlaybackManager
import com.crazyman28.musicapp.playback.PlaybackManager
import com.crazyman28.musicapp.playback.VolumeControl
import com.crazyman28.musicapp.ui.aichat.AiChatListViewModel
import com.crazyman28.musicapp.ui.aichat.AiChatViewModel
import com.crazyman28.musicapp.ui.ask.AskViewModel
import com.crazyman28.musicapp.ui.artist.ArtistViewModel
import com.crazyman28.musicapp.ui.candidates.CandidatePickerViewModel
import com.crazyman28.musicapp.ui.candidates.PendingSongQueryHolder
import com.crazyman28.musicapp.ui.common.SongActionsViewModel
import com.crazyman28.musicapp.ui.library.LibraryViewModel
import com.crazyman28.musicapp.ui.models.ModelsViewModel
import com.crazyman28.musicapp.ui.nowplaying.PlayerViewModel
import com.crazyman28.musicapp.ui.playlist.PlaylistDetailViewModel
import com.crazyman28.musicapp.ui.search.SearchViewModel
import com.crazyman28.musicapp.ui.settings.SettingsViewModel
import com.crazyman28.musicapp.desktop.settings.DesktopSettings
import com.crazyman28.musicapp.desktop.sync.SyncHostController
import com.crazyman28.musicapp.sync.MusicLibraryPaths
import com.crazyman28.musicapp.sync.SyncEngine
import com.crazyman28.musicapp.sync.NetworkPolicy
import com.crazyman28.musicapp.util.AppPaths
import com.crazyman28.musicapp.util.OsFamily
import java.io.File
import okhttp3.OkHttpClient
import org.koin.core.module.dsl.viewModel
import org.koin.dsl.module

val desktopModule = module {
    includes(syncModule(platform = OsFamily.of().syncPlatformName(), deviceName = ::desktopDeviceName))
    single<MusicLibraryPaths> { MusicLibraryPaths { AppPaths.default.createMusicDir() } }
    // A computer on mains power and a home network: nothing to hold back.
    single<NetworkPolicy> { NetworkPolicy.Unmetered }
    single {
        SyncHostController(
            connections = get<SyncEngine>(),
            coordinator = get(),
            settings = get(),
            hubDir = { AppPaths.default.createHubDir() },
            musicDir = { AppPaths.default.createMusicDir() },
            scope = get(SyncScope),
            hostName = ::desktopDeviceName,
        )
    }

    single<AppDatabase> { buildAppDatabase() }
    single { get<AppDatabase>().songDao() }
    single { get<AppDatabase>().playlistDao() }
    single { get<AppDatabase>().playlistSongCrossRefDao() }
    single { get<AppDatabase>().chatSessionDao() }
    single { get<AppDatabase>().chatMessageDao() }
    single { get<AppDatabase>().labelDao() }

    single<OkHttpClient> { AppHttpClient.instance }

    single<KeyValueStore> { DesktopKeyValueStore() }
    single { AppPreferences(get()) }
    single<SecurePrefs> { DesktopSecurePrefs(appStorageDir()) }
    single<MistralClient> { MistralClientImpl(get(), get()) }
    single { NewPipeSearchSource() }
    single { NewPipeStreamResolver() }
    single<YouTubeSearchRepository> { YouTubeSearchRepositoryImpl(get()) }
    single<SongSearchRepository> { SongSearchRepositoryImpl(get(), get()) }
    single { PlaylistRepository(get(), get(), get(), get()) }
    single { ChatRepository(get(), get()) }
    single { LabelRepository(get(), get()) }
    single { LibraryChatToolExecutor(get(), get(), get(), get()) }
    single { LibraryChatAssistant(get(), get(), get()) }
    single<DownloadRepository> { DesktopDownloadRepository(get(), get(), get()) }
    single<SpotifyImportRepository> { DesktopSpotifyImportRepository(get(), get(), get(), get()) }
    single { BackupRepository(get(), get()) }
    single { DesktopPlaybackManager(get()) }
    single<PlaybackManager> { get<DesktopPlaybackManager>() }
    single<VolumeControl> { get<DesktopPlaybackManager>() }
    single { DesktopSettings(get()) }
    // Drag-and-drop import: dropped songs land in the same music folder as downloads.
    single { LocalLibraryImporter(get(), { AppPaths.default.createMusicDir() }) }
    single<DiscordPresenceTransport> { desktopDiscordTransport() }
    single {
        DiscordPresenceController(
            playback = get<PlaybackManager>().state,
            preferences = get(),
            transport = get(),
            scope = CoroutineScope(SupervisorJob() + Dispatchers.Default),
        )
    }
    single { PendingSongQueryHolder() }
    // Built-in on-device AI: GGUF models in the app data folder, run by llama.cpp.
    single { DesktopLocalModelStore(AppPaths.default.createModelsDir(), get()) }
    single<LocalModelStore> { get<DesktopLocalModelStore>() }
    single { DesktopOnDeviceAiEngine(get<LocalModelStore>().activeModel, LlamaCppBackend(nativeDir = AppPaths.default.createNativeDir())) }
    single<OnDeviceAiEngine> { get<DesktopOnDeviceAiEngine>() }
    single { SongAi(get(), get(), get(), get()) }

    viewModel { ArtistViewModel(get(), get(), get()) }
    viewModel { AiChatListViewModel(get()) }
    viewModel { AiChatViewModel(get(), get(), get(), get(), get(), get(), get()) }
    viewModel { AskViewModel(get(), get(), get(), get(), get(), get(), get(), get()) }
    viewModel { CandidatePickerViewModel(get(), get(), get(), get(), get()) }
    viewModel { SongActionsViewModel(get(), get()) }
    viewModel { LibraryViewModel(get(), get(), get(), get(), get(), get()) }
    viewModel { PlayerViewModel(get(), get(), get()) }
    viewModel { PlaylistDetailViewModel(get(), get(), get()) }
    viewModel { SearchViewModel(get(), get(), get(), get(), get(), get(), get()) }
    viewModel { ModelsViewModel(get(), get(), get(), totalRamGb()) }
    viewModel { SettingsViewModel(get(), get(), get(), get(), get(), get(), get(), get()) }
}

fun appStorageDir(): File = AppPaths.default.createSecretsDir()

private fun OsFamily.syncPlatformName(): String = when (this) {
    OsFamily.WINDOWS -> "windows"
    OsFamily.MAC -> "macos"
    OsFamily.LINUX -> "linux"
}

/** What this computer is called on the host's device list: its host name, or a plain fallback. */
private fun desktopDeviceName(): String =
    runCatching { java.net.InetAddress.getLocalHost().hostName }.getOrNull()?.takeIf { it.isNotBlank() && it != "localhost" }
        ?: "Desktop computer"
