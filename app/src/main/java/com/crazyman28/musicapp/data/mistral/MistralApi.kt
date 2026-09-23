package com.crazyman28.musicapp.data.mistral

import retrofit2.Response
import okhttp3.ResponseBody
import retrofit2.http.Body
import retrofit2.http.GET
import retrofit2.http.Header
import retrofit2.http.POST

interface MistralApi {
    @POST("v1/chat/completions")
    suspend fun chatCompletions(
        @Header("Authorization") bearerToken: String,
        @Body request: ChatCompletionRequest,
    ): Response<ChatCompletionResponse>

    /** Lists models available to the key - doubles as a cheap "test connection" call. */
    @GET("v1/models")
    suspend fun listModels(
        @Header("Authorization") bearerToken: String,
    ): Response<ResponseBody>

    companion object {
        const val BASE_URL = "https://api.mistral.ai/"
    }
}
