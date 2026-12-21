package com.crazyman28.musicapp

import android.app.Application
import coil3.ImageLoader
import coil3.PlatformContext
import coil3.SingletonImageLoader
import coil3.network.okhttp.OkHttpNetworkFetcherFactory
import com.crazyman28.musicapp.data.network.AppHttpClient
import com.crazyman28.musicapp.data.newpipe.NewPipeInit
import com.crazyman28.musicapp.di.SyncScope
import com.crazyman28.musicapp.presence.DiscordPresenceController
import com.crazyman28.musicapp.di.appModule
import com.crazyman28.musicapp.sync.SyncCoordinator
import com.crazyman28.musicapp.sync.SyncScheduler
import com.crazyman28.musicapp.util.AppContextHolder
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.launch
import org.koin.android.ext.koin.androidContext
import org.koin.androidx.workmanager.koin.workManagerFactory
import org.koin.core.context.startKoin

class MusicApp : Application(), SingletonImageLoader.Factory {

    override fun onCreate() {
        super.onCreate()
        AppContextHolder.context = this
        startKoin {
            androidContext(this@MusicApp)
            workManagerFactory()
            modules(appModule)
        }
        NewPipeInit.ensureInitialized()
        // Sync only does anything once this device is paired; until then both just wait. Building them reads
        // the encrypted preferences (a Keystore round trip), so keep that off the main thread at launch.
        val koin = org.koin.core.context.GlobalContext.get()
        koin.get<CoroutineScope>(SyncScope).launch {
            koin.get<SyncCoordinator>().start()
            koin.get<SyncScheduler>().start()
        }
        // "Listening to ..." on Discord. Sends nothing unless the user turned it on and connected. When
        // the process ends, Discord drops the SDK's connection and clears what was showing.
        koin.get<DiscordPresenceController>().start()
    }

    override fun newImageLoader(context: PlatformContext): ImageLoader =
        ImageLoader.Builder(context)
            .components { add(OkHttpNetworkFetcherFactory(callFactory = { AppHttpClient.instance })) }
            .build()
}
