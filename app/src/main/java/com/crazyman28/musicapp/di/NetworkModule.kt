package com.crazyman28.musicapp.di

import com.crazyman28.musicapp.data.mistral.MistralApi
import com.crazyman28.musicapp.data.network.AppHttpClient
import com.crazyman28.musicapp.data.youtube.YouTubeDataApi
import dagger.Module
import dagger.Provides
import dagger.hilt.InstallIn
import dagger.hilt.components.SingletonComponent
import javax.inject.Qualifier
import javax.inject.Singleton
import kotlinx.serialization.json.Json
import okhttp3.MediaType.Companion.toMediaType
import okhttp3.OkHttpClient
import retrofit2.Retrofit
import retrofit2.converter.kotlinx.serialization.asConverterFactory

@Qualifier
@Retention(AnnotationRetention.BINARY)
annotation class MistralRetrofit

@Qualifier
@Retention(AnnotationRetention.BINARY)
annotation class YouTubeRetrofit

@Module
@InstallIn(SingletonComponent::class)
object NetworkModule {

    private val json = Json { ignoreUnknownKeys = true; isLenient = true }

    @Provides
    @Singleton
    fun provideOkHttpClient(): OkHttpClient = AppHttpClient.instance

    @Provides
    @Singleton
    @MistralRetrofit
    fun provideMistralRetrofit(client: OkHttpClient): Retrofit =
        Retrofit.Builder()
            .baseUrl(MistralApi.BASE_URL)
            .client(client)
            .addConverterFactory(json.asConverterFactory("application/json".toMediaType()))
            .build()

    @Provides
    @Singleton
    @YouTubeRetrofit
    fun provideYouTubeRetrofit(client: OkHttpClient): Retrofit =
        Retrofit.Builder()
            .baseUrl(YouTubeDataApi.BASE_URL)
            .client(client)
            .addConverterFactory(json.asConverterFactory("application/json".toMediaType()))
            .build()

    @Provides
    @Singleton
    fun provideMistralApi(@MistralRetrofit retrofit: Retrofit): MistralApi =
        retrofit.create(MistralApi::class.java)

    @Provides
    @Singleton
    fun provideYouTubeDataApi(@YouTubeRetrofit retrofit: Retrofit): YouTubeDataApi =
        retrofit.create(YouTubeDataApi::class.java)
}
