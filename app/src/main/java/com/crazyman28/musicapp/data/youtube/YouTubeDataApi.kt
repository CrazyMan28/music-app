package com.crazyman28.musicapp.data.youtube

import okhttp3.ResponseBody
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
        @Query("pageToken") pageToken: String? = null,
    ): Response<YouTubeSearchResponse>

    /** 1-quota-unit lookup used to verify a key works (search costs 100 units). */
    @GET("youtube/v3/videos")
    suspend fun videos(
        @Query("id") id: String,
        @Query("key") apiKey: String,
        @Query("part") part: String = "id",
    ): Response<ResponseBody>

    companion object {
        const val BASE_URL = "https://www.googleapis.com/"
    }
}
