package com.crazyman28.musicapp.di

import android.app.Application
import android.content.Context
import androidx.test.core.app.ApplicationProvider
import androidx.work.Configuration
import androidx.work.ListenableWorker
import androidx.work.testing.TestListenableWorkerBuilder
import androidx.work.testing.WorkManagerTestInitHelper
import com.crazyman28.musicapp.data.download.DownloadWorker
import com.crazyman28.musicapp.data.localai.ModelDownloadWorker
import com.crazyman28.musicapp.data.settings.SecurePrefs
import com.crazyman28.musicapp.data.spotify.SpotifyImportWorker
import com.crazyman28.musicapp.sync.SyncWorker
import org.junit.After
import org.junit.Assert.assertTrue
import org.junit.Before
import org.junit.Test
import org.junit.runner.RunWith
import org.koin.android.ext.koin.androidContext
import org.koin.androidx.workmanager.factory.KoinWorkerFactory
import org.koin.core.context.startKoin
import org.koin.core.context.stopKoin
import org.koin.dsl.module
import org.robolectric.RobolectricTestRunner
import org.robolectric.annotation.Config

/**
 * Builds every worker exactly the way WorkManager does in the app: through [KoinWorkerFactory]
 * with the real [appModule]. If a definition can't be resolved, WorkManager can't create the
 * worker and the download fails before doWork() - "The download never started".
 */
@RunWith(RobolectricTestRunner::class)
@Config(sdk = [35], application = Application::class)
class WorkerModuleTest {

    private lateinit var context: Context

    @Before
    fun setUp() {
        context = ApplicationProvider.getApplicationContext()
        WorkManagerTestInitHelper.initializeTestWorkManager(context, Configuration.Builder().build())
        startKoin {
            androidContext(context)
            allowOverride(true)
            // Robolectric has no AndroidKeyStore; everything else is the real appModule.
            modules(appModule, module { single<SecurePrefs> { FakeSecurePrefs() } })
        }
    }

    @After
    fun tearDown() = stopKoin()

    private inline fun <reified W : ListenableWorker> build(): ListenableWorker =
        TestListenableWorkerBuilder<W>(context).setWorkerFactory(KoinWorkerFactory()).build()

    @Test
    fun downloadWorker_isCreatedByKoinWorkerFactory() {
        assertTrue(build<DownloadWorker>() is DownloadWorker)
    }

    @Test
    fun modelDownloadWorker_isCreatedByKoinWorkerFactory() {
        assertTrue(build<ModelDownloadWorker>() is ModelDownloadWorker)
    }

    @Test
    fun spotifyImportWorker_isCreatedByKoinWorkerFactory() {
        assertTrue(build<SpotifyImportWorker>() is SpotifyImportWorker)
    }

    @Test
    fun syncWorker_isCreatedByKoinWorkerFactory() {
        assertTrue(build<SyncWorker>() is SyncWorker)
    }
}

private class FakeSecurePrefs : SecurePrefs {
    override var mistralApiKey: String? = null
    override var mistralModel: String = "test"
    override var youtubeApiKey: String? = null
    override var openRouterApiKey: String? = null
    override var openRouterModel: String? = null
    override var localServerUrl: String = "http://localhost:11434/v1"
    override var localServerModel: String? = null
    override var defaultPlaylistId: Long? = null
    override var syncConnectionJson: String? = null
    override var syncCursorJson: String? = null
}
