package com.crazyman28.musicapp.di

import com.crazyman28.musicapp.data.db.AppDatabase
import com.crazyman28.musicapp.data.sync.SyncController
import com.crazyman28.musicapp.sync.DefaultSyncController
import com.crazyman28.musicapp.sync.NetworkPolicy
import com.crazyman28.musicapp.sync.SecurePrefsSyncCredentialStore
import com.crazyman28.musicapp.sync.SyncCoordinator
import com.crazyman28.musicapp.sync.SyncCredentialStore
import com.crazyman28.musicapp.sync.SyncEngine
import com.crazyman28.musicapp.sync.SyncPolicy
import com.crazyman28.musicapp.sync.SyncRunner
import com.crazyman28.musicapp.ui.sync.SyncViewModel
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import org.koin.core.module.dsl.viewModel
import org.koin.core.qualifier.named
import org.koin.dsl.module

/** Qualifies the scope sync work runs in: it lives as long as the process and survives a failed pass. */
val SyncScope = named("sync-scope")

/**
 * Everything sync needs that is the same on Android and desktop. Each platform module still has to
 * provide [com.crazyman28.musicapp.sync.MusicLibraryPaths] and [com.crazyman28.musicapp.sync.NetworkPolicy].
 *
 * Nothing here starts work on its own: the app calls [SyncCoordinator.start] once Koin is up, so
 * simply creating a Koin graph (as the worker tests do) never opens the database.
 */
fun syncModule(platform: String, deviceName: () -> String) = module {
    single(SyncScope) { CoroutineScope(SupervisorJob() + Dispatchers.Default) }
    single<SyncCredentialStore> { SecurePrefsSyncCredentialStore(get()) }
    single {
        val preferences = get<com.crazyman28.musicapp.data.settings.AppPreferences>()
        SyncEngine(
            db = get<AppDatabase>(),
            playlistRepository = get(),
            appPreferences = preferences,
            credentials = get(),
            musicPaths = get(),
            network = get(),
            policy = { SyncPolicy(wifiOnly = preferences.syncWifiOnly.value) },
        )
    }
    single<SyncRunner> { get<SyncEngine>() }
    single {
        SyncCoordinator(
            runner = get(),
            scope = get(SyncScope),
            autoSync = get<com.crazyman28.musicapp.data.settings.AppPreferences>().syncAuto,
            localChanges = SyncCoordinator.localChanges(get(), get()),
        )
    }
    single<SyncController> {
        DefaultSyncController(get(), get(), get(SyncScope), deviceName, platform, supportsWifiOnly = get<NetworkPolicy>().detectsMeteredNetworks)
    }
    viewModel { SyncViewModel(get(), get()) }
}
