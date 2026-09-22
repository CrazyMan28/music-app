package com.crazyman28.musicapp.data.network

import java.util.concurrent.TimeUnit
import okhttp3.OkHttpClient
import okhttp3.logging.HttpLoggingInterceptor

/**
 * A single shared OkHttpClient instance used both for Retrofit (Mistral/YouTube) calls and for
 * NewPipeExtractor's Downloader + the final audio-stream download - see NewPipeDownloaderImpl
 * for why sharing one client/User-Agent across extraction and download matters.
 */
object AppHttpClient {
    val instance: OkHttpClient by lazy {
        OkHttpClient.Builder()
            .connectTimeout(20, TimeUnit.SECONDS)
            .readTimeout(60, TimeUnit.SECONDS)
            .writeTimeout(60, TimeUnit.SECONDS)
            .addInterceptor(
                HttpLoggingInterceptor().apply {
                    level = HttpLoggingInterceptor.Level.BASIC
                },
            )
            .build()
    }
}
