package com.crazyman28.musicapp.data.youtube

import retrofit2.Response
import retrofit2.http.GET
import retrofit2.http.Query

interface YouTubeDataApi {
    @GET("youtube/v3/search")
    suspend fun search(
        @Query("q") query: String,
        @Query("key") apiKey: String,
        @Query("part") part: String = "snippet",
        @Query("type") type: String = "video",
        @Query("videoCategoryId") videoCategoryId: String = "10", // Music
        @Query("maxResults") maxResults: Int = 15,
    ): Response<YouTubeSearchResponse>

    companion object {
        const val BASE_URL = "https://www.googleapis.com/"
    }
}
