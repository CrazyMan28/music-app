package com.crazyman28.musicapp.data.network

import io.ktor.client.HttpClient
import io.ktor.client.engine.okhttp.OkHttp
import io.ktor.client.plugins.contentnegotiation.ContentNegotiation
import io.ktor.serialization.kotlinx.json.json
import java.util.concurrent.TimeUnit
import kotlinx.serialization.json.Json

/** Ktor client for the AI/YouTube JSON APIs, wrapping the same OkHttpClient/connection pool
 * that NewPipeExtractor and the raw audio-file download also use (see AppHttpClient). */
object AppKtorClient {
    val instance: HttpClient by lazy {
        HttpClient(OkHttp) {
            engine { preconfigured = AppHttpClient.instance }
            expectSuccess = false
            install(ContentNegotiation) {
                json(Json { ignoreUnknownKeys = true; isLenient = true; explicitNulls = false })
            }
        }
    }

    /**
     * For a local AI server (Ollama, LM Studio) on this computer: it answers in one piece only once
     * the whole reply is written, and on a modest PC loading the model plus writing the answer can
     * take minutes, so the read timeout is far longer. Connecting fails fast instead - when nothing
     * listens on the port the user should hear "start Ollama" straight away.
     */
    val localAiInstance: HttpClient by lazy {
        HttpClient(OkHttp) {
            engine {
                preconfigured = AppHttpClient.instance.newBuilder()
                    .connectTimeout(5, TimeUnit.SECONDS)
                    .readTimeout(5, TimeUnit.MINUTES)
                    .build()
            }
            expectSuccess = false
        }
    }
}
