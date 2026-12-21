package com.crazyman28.musicapp.data.localai

import java.util.concurrent.TimeUnit
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertTrue
import okhttp3.OkHttpClient
import okhttp3.Request

/**
 * Checks every catalog link against Hugging Face: it must download without a sign-in and be exactly
 * the size the catalog shows (the download is verified against that size). Needs the internet, so
 * it only runs with MUSICAPP_CHECK_MODEL_URLS=1.
 */
class CatalogUrlsOnlineTest {
    private val client = OkHttpClient.Builder().callTimeout(60, TimeUnit.SECONDS).build()

    @Test
    fun everyCatalogLinkDownloadsWithoutASignInAndMatchesItsSize() {
        if (System.getenv("MUSICAPP_CHECK_MODEL_URLS") != "1") {
            println("Skipped: set MUSICAPP_CHECK_MODEL_URLS=1 to check the model links online.")
            return
        }
        (LocalModelCatalog.mediaPipe + LocalModelCatalog.gguf).forEach { spec ->
            client.newCall(Request.Builder().url(spec.url).head().build()).execute().use { response ->
                assertTrue(response.isSuccessful, "${spec.id}: HTTP ${response.code} for ${spec.url}")
                assertEquals(spec.sizeBytes, response.header("Content-Length")?.toLong(), "${spec.id} size")
            }
            println("OK ${spec.id} ${spec.sizeBytes}")
        }
    }
}
