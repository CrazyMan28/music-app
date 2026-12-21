package com.crazyman28.musicapp.data.mistral

import com.crazyman28.musicapp.data.settings.AiProvider
import kotlin.test.Test
import kotlin.test.assertFalse
import kotlin.test.assertTrue

class AiProviderMessagesTest {
    private val mistral = AiEndpoint(AiProvider.MISTRAL, AiEndpoints.MISTRAL_BASE_URL, "key", "mistral-small-latest")

    @Test
    fun mistralOutOfCreditSaysToAddCreditNotToActivateAFreePlan() {
        // Mistral's free plan no longer covers the API: every call answers 402 until credit is added.
        val message = AiProviderMessages.httpError(mistral, 402)

        assertFalse("free plan" in message, message)
        assertTrue("add credit" in message.lowercase(), message)
        assertTrue("console.mistral.ai" in message, message)
        assertTrue("OpenRouter" in message, message)
    }

    @Test
    fun aRejectedMistralKeySaysWhereToMakeANewOne() {
        val message = AiProviderMessages.httpError(mistral, 401)

        assertTrue("console.mistral.ai/api-keys" in message, message)
    }
}
