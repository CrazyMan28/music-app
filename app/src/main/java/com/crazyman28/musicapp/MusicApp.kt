package com.crazyman28.musicapp

import android.app.Application
import coil3.ImageLoader
import coil3.PlatformContext
import coil3.SingletonImageLoader
import coil3.network.okhttp.OkHttpNetworkFetcherFactory
import com.crazyman28.musicapp.data.network.AppHttpClient
import com.crazyman28.musicapp.data.newpipe.NewPipeInit
import com.crazyman28.musicapp.di.appModule
import com.crazyman28.musicapp.util.AppContextHolder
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
    }

    override fun newImageLoader(context: PlatformContext): ImageLoader =
        ImageLoader.Builder(context)
            .components { add(OkHttpNetworkFetcherFactory(callFactory = { AppHttpClient.instance })) }
            .build()
}
