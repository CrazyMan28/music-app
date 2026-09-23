package com.crazyman28.musicapp.data.localai

import com.crazyman28.musicapp.data.ai.SongAi
import org.junit.Assert.assertTrue
import org.junit.Test

class LocalModelRepositoryAndSongAiTest {

    @Test
    fun `file names from links are made safe for storage`() {
        org.junit.Assert.assertEquals("my_model_.task", LocalModelRepository.sanitizeFileName("my model?.task"))
        org.junit.Assert.assertEquals("etc_passwd.task", LocalModelRepository.sanitizeFileName("..etc/passwd.task"))
    }

    @Test
    fun `local discovery prompt asks for fewer songs`() {
        assertTrue("array of ${SongAi.LOCAL_SONG_COUNT} objects" in SongAi.LOCAL_DISCOVERY_PROMPT)
    }
}
