package com.crazyman28.musicapp.di

import android.content.Context
import androidx.work.WorkManager
import com.crazyman28.musicapp.BuildConfig
import com.crazyman28.musicapp.data.ai.AndroidOnDeviceAiEngine
import com.crazyman28.musicapp.data.ai.OnDeviceAiEngine
import com.crazyman28.musicapp.data.ai.totalRamGb
import com.crazyman28.musicapp.data.ai.SongAi
import com.crazyman28.musicapp.data.aichat.LibraryChatAssistant
import com.crazyman28.musicapp.data.aichat.LibraryChatToolExecutor
import com.crazyman28.musicapp.data.backup.BackupRepository
import com.crazyman28.musicapp.data.db.AppDatabase
import com.crazyman28.musicapp.data.db.buildAppDatabase
import com.crazyman28.musicapp.data.download.DownloadNotifications
import com.crazyman28.musicapp.data.download.DownloadWorker
import com.crazyman28.musicapp.data.localai.LocalLlm
import com.crazyman28.musicapp.data.localai.LocalModelRepository
import com.crazyman28.musicapp.data.localai.LocalModelStore
import com.crazyman28.musicapp.data.localai.ModelDownloadWorker
import com.crazyman28.musicapp.data.mistral.MistralClient
import com.crazyman28.musicapp.data.mistral.MistralClientImpl
import com.crazyman28.musicapp.data.network.AppHttpClient
import com.crazyman28.musicapp.data.newpipe.NewPipeSearchSource
import com.crazyman28.musicapp.data.newpipe.NewPipeStreamResolver
import com.crazyman28.musicapp.data.repository.AndroidDownloadRepository
import com.crazyman28.musicapp.data.repository.ChatRepository
import com.crazyman28.musicapp.data.repository.DownloadRepository
import com.crazyman28.musicapp.data.repository.LabelRepository
import com.crazyman28.musicapp.data.repository.PlaylistRepository
import com.crazyman28.musicapp.data.repository.SongSearchRepository
import com.crazyman28.musicapp.data.repository.SongSearchRepositoryImpl
import com.crazyman28.musicapp.data.settings.AndroidKeyValueStore
import com.crazyman28.musicapp.data.settings.AndroidSecurePrefs
import com.crazyman28.musicapp.data.settings.AppPreferences
import com.crazyman28.musicapp.data.settings.KeyValueStore
import com.crazyman28.musicapp.data.settings.SecurePrefs
import com.crazyman28.musicapp.data.spotify.AndroidSpotifyImportRepository
import com.crazyman28.musicapp.data.spotify.SpotifyImportRepository
import com.crazyman28.musicapp.data.spotify.SpotifyImportWorker
import com.crazyman28.musicapp.data.youtube.YouTubeSearchRepository
import com.crazyman28.musicapp.data.youtube.YouTubeSearchRepositoryImpl
import com.crazyman28.musicapp.playback.AndroidPlaybackManager
import com.crazyman28.musicapp.playback.PlaybackResumeStore
import com.crazyman28.musicapp.playback.SleepTimer
import com.crazyman28.musicapp.util.currentTimeMillis
import com.crazyman28.musicapp.playback.PlaybackManager
import com.crazyman28.musicapp.presence.AndroidDiscordTokenStore
import com.crazyman28.musicapp.presence.AndroidDiscordTransport
import com.crazyman28.musicapp.presence.DiscordPresenceController
import com.crazyman28.musicapp.presence.DiscordPresenceTransport
import com.crazyman28.musicapp.presence.DiscordTokenStore
import com.crazyman28.musicapp.presence.NativeDiscordBridge
import com.crazyman28.musicapp.sync.AndroidMusicLibraryPaths
import com.crazyman28.musicapp.sync.AndroidNetworkPolicy
import com.crazyman28.musicapp.sync.MusicLibraryPaths
import com.crazyman28.musicapp.sync.NetworkPolicy
import com.crazyman28.musicapp.sync.SyncNotifications
import com.crazyman28.musicapp.sync.SyncScheduler
import com.crazyman28.musicapp.sync.SyncWorker
import com.crazyman28.musicapp.ui.aichat.AiChatListViewModel
import com.crazyman28.musicapp.ui.aichat.AiChatViewModel
import com.crazyman28.musicapp.ui.artist.ArtistViewModel
import com.crazyman28.musicapp.ui.ask.AskViewModel
import com.crazyman28.musicapp.ui.candidates.CandidatePickerViewModel
import com.crazyman28.musicapp.ui.candidates.PendingSongQueryHolder
import com.crazyman28.musicapp.ui.common.SongActionsViewModel
import com.crazyman28.musicapp.ui.library.LibraryViewModel
import com.crazyman28.musicapp.ui.models.ModelsViewModel
import com.crazyman28.musicapp.ui.nowplaying.PlayerViewModel
import com.crazyman28.musicapp.ui.playlist.PlaylistDetailViewModel
import com.crazyman28.musicapp.ui.search.SearchViewModel
import com.crazyman28.musicapp.ui.settings.SettingsViewModel
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import okhttp3.OkHttpClient
import org.koin.android.ext.koin.androidContext
import org.koin.androidx.workmanager.dsl.worker
import org.koin.core.module.dsl.viewModel
import org.koin.dsl.module

// Replaces Hilt entirely: di/DatabaseModule.kt, di/NetworkModule.kt, and every @Inject/@HiltViewModel/@HiltWorker class.
val appModule = module {
    includes(syncModule(platform = "android", deviceName = ::androidDeviceName))

    single<AppDatabase> { buildAppDatabase(get()) }
    single { get<AppDatabase>().songDao() }
    single { get<AppDatabase>().playlistDao() }
    single { get<AppDatabase>().playlistSongCrossRefDao() }
    single { get<AppDatabase>().chatSessionDao() }
    single { get<AppDatabase>().chatMessageDao() }
    single { get<AppDatabase>().labelDao() }

    single<OkHttpClient> { AppHttpClient.instance }

    single<KeyValueStore> { AndroidKeyValueStore(get()) }
    single { AppPreferences(get()) }
    single<SecurePrefs> { AndroidSecurePrefs(get()) }
    single { DownloadNotifications(get()) }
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
    single { WorkManager.getInstance(get()) }
    single<DownloadRepository> { AndroidDownloadRepository(get(), get()) }
    single<SpotifyImportRepository> { AndroidSpotifyImportRepository(get()) }
    single { BackupRepository(get(), get()) }
    single<PlaybackManager> { AndroidPlaybackManager(get(), get(), PlaybackResumeStore(get())) }
    single {
        val playback = get<PlaybackManager>()
        SleepTimer(playback.state, playback::pause, CoroutineScope(SupervisorJob() + Dispatchers.Main), ::currentTimeMillis)
    }
    single { PendingSongQueryHolder() }
    single { LocalLlm(get()) }
    single { LocalModelRepository(get(), get()) }
    single<LocalModelStore> { get<LocalModelRepository>() }
    single<DiscordTokenStore> { AndroidDiscordTokenStore(get()) }
    single<DiscordPresenceTransport> {
        AndroidDiscordTransport(BuildConfig.DISCORD_APP_ID, NativeDiscordBridge.loadOrNull(), get())
    }
    single {
        DiscordPresenceController(
            playback = get<PlaybackManager>().state,
            preferences = get(),
            transport = get(),
            scope = CoroutineScope(SupervisorJob() + Dispatchers.Default),
        )
    }
    single<OnDeviceAiEngine> { AndroidOnDeviceAiEngine(get(), get()) }
    single { SongAi(get(), get(), get(), get()) }

    // KoinWorkerFactory only passes parametersOf(workerParameters) - the Context is NOT in params.
    // Asking params for it throws, WorkManager can't build the worker, and every song/model
    // download fails before doWork() runs ("The download never started"). Take the Context
    // from Koin instead; WorkerModuleTest guards this.
    worker { params -> DownloadWorker(androidContext(), params.get(), get(), get(), get(), get()) }
    worker { params -> ModelDownloadWorker(androidContext(), params.get(), get(), get(), get()) }
    worker { params -> SpotifyImportWorker(androidContext(), params.get(), get(), get(), get(), get(), get()) }
    worker { params -> SyncWorker(androidContext(), params.get(), get(), get()) }

    single<MusicLibraryPaths> { AndroidMusicLibraryPaths(get()) }
    single<NetworkPolicy> { AndroidNetworkPolicy(get()) }
    single { SyncNotifications(get()) }
    single { SyncScheduler(get(), get(), get(), get(SyncScope)) }

    viewModel { ArtistViewModel(get(), get(), get()) }
    viewModel { AiChatListViewModel(get()) }
    viewModel { AiChatViewModel(get(), get(), get(), get(), get(), get(), get()) }
    viewModel { AskViewModel(get(), get(), get(), get(), get(), get(), get(), get()) }
    viewModel { CandidatePickerViewModel(get(), get(), get(), get(), get()) }
    viewModel { SongActionsViewModel(get(), get()) }
    viewModel { LibraryViewModel(get(), get(), get(), get(), get(), get()) }
    viewModel { ModelsViewModel(get(), get(), get(), totalRamGb()) }
    viewModel { PlayerViewModel(get(), get(), get(), get()) }
    viewModel { PlaylistDetailViewModel(get(), get(), get()) }
    viewModel { SearchViewModel(get(), get(), get(), get(), get(), get(), get()) }
    viewModel { SettingsViewModel(get(), get(), get(), get(), get(), get(), get(), get()) }
}

/** What this phone is called on the hub's device list, e.g. "Google Pixel 8". */
private fun androidDeviceName(): String {
    val manufacturer = android.os.Build.MANUFACTURER.orEmpty().replaceFirstChar { it.uppercase() }
    val model = android.os.Build.MODEL.orEmpty()
    return when {
        model.isBlank() -> "Android phone"
        model.startsWith(manufacturer, ignoreCase = true) -> model
        else -> "$manufacturer $model".trim()
    }
}
