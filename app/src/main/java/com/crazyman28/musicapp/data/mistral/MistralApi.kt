package com.crazyman28.musicapp.data.mistral

import retrofit2.Response
import retrofit2.http.Body
import retrofit2.http.Header
import retrofit2.http.POST

interface MistralApi {
    @POST("v1/chat/completions")
    suspend fun chatCompletions(
        @Header("Authorization") bearerToken: String,
        @Body request: ChatCompletionRequest,
    ): Response<ChatCompletionResponse>

    companion object {
        const val BASE_URL = "https://api.mistral.ai/"
    }
}
