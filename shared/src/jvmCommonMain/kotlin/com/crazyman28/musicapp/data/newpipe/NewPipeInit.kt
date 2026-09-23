package com.crazyman28.musicapp.data.newpipe

import com.crazyman28.musicapp.data.network.AppHttpClient
import java.util.concurrent.atomic.AtomicBoolean
import org.schabi.newpipe.extractor.NewPipe

object NewPipeInit {
    private val initialized = AtomicBoolean(false)

    /** Must run once before any NewPipeExtractor call (search or stream resolution). */
    fun ensureInitialized() {
        if (initialized.compareAndSet(false, true)) {
            NewPipe.init(NewPipeDownloaderImpl(AppHttpClient.instance))
        }
    }
}
