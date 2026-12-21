package com.crazyman28.musicapp.data.mistral

import com.crazyman28.musicapp.data.settings.AiProvider
import kotlin.test.Test
import kotlin.test.assertFalse
import kotlin.test.assertTrue

class AiSetupHintDesktopTest {

    @Test
    fun onAComputerTheOfflineRouteTalksAboutTheComputerNotAPhone() {
        val hint = AiProviderMessages.setupHint(AiProvider.MISTRAL, offerOnDevice = true)
        assertTrue("on this computer" in hint, hint)
        assertFalse("phone" in hint, hint)
    }
}
