package com.crazyman28.musicapp.data.network

import io.ktor.client.HttpClient
import io.ktor.client.engine.okhttp.OkHttp
import io.ktor.client.plugins.contentnegotiation.ContentNegotiation
import io.ktor.serialization.kotlinx.json.json
import kotlinx.serialization.json.Json

/** Ktor client for the Mistral/YouTube JSON APIs, wrapping the same OkHttpClient/connection pool
 * that NewPipeExtractor and the raw audio-file download also use (see AppHttpClient). */
object AppKtorClient {
    val instance: HttpClient by lazy {
        HttpClient(OkHttp) {
            engine { preconfigured = AppHttpClient.instance }
            expectSuccess = false
            install(ContentNegotiation) {
                json(Json { ignoreUnknownKeys = true; isLenient = true; encodeDefaults = false; explicitNulls = false })
            }
        }
    }
}
