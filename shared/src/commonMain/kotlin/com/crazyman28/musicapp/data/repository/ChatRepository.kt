package com.crazyman28.musicapp.data.repository

import com.crazyman28.musicapp.data.db.ChatMessageDao
import com.crazyman28.musicapp.data.db.ChatMessageEntity
import com.crazyman28.musicapp.data.db.ChatSessionDao
import com.crazyman28.musicapp.data.db.ChatSessionEntity
import com.crazyman28.musicapp.util.currentTimeMillis
import kotlinx.coroutines.flow.Flow

class ChatRepository(
    private val sessionDao: ChatSessionDao,
    private val messageDao: ChatMessageDao,
) {
    fun observeSessions(): Flow<List<ChatSessionEntity>> = sessionDao.observeAll()

    fun observeSession(id: Long): Flow<ChatSessionEntity?> = sessionDao.observeById(id)

    fun observeMessages(sessionId: Long): Flow<List<ChatMessageEntity>> = messageDao.observeForSession(sessionId)

    suspend fun createSession(title: String = "New chat"): Long {
        val now = currentTimeMillis()
        return sessionDao.insert(
            ChatSessionEntity(
                title = title,
                createdAt = now,
                updatedAt = now,
            ),
        )
    }

    suspend fun renameSession(id: Long, title: String) {
        sessionDao.updateTitle(id, title.trim().ifBlank { "New chat" }, currentTimeMillis())
    }

    suspend fun deleteSession(id: Long) {
        messageDao.deleteForSession(id)
        sessionDao.delete(id)
    }

    suspend fun appendMessage(
        sessionId: Long,
        role: String,
        content: String,
        toolCallsJson: String? = null,
        toolCallId: String? = null,
        toolName: String? = null,
    ): Long {
        val now = currentTimeMillis()
        val id = messageDao.insert(
            ChatMessageEntity(
                sessionId = sessionId,
                role = role,
                content = content,
                toolCallsJson = toolCallsJson,
                toolCallId = toolCallId,
                toolName = toolName,
                createdAt = now,
            ),
        )
        sessionDao.touch(sessionId, now)
        return id
    }

    suspend fun deleteMessage(id: Long) = messageDao.deleteById(id)

    /** Drops a failed/incomplete turn starting at [fromMessageId] (inclusive). */
    suspend fun deleteFromMessage(sessionId: Long, fromMessageId: Long) =
        messageDao.deleteFromId(sessionId, fromMessageId)

    suspend fun listMessages(sessionId: Long): List<ChatMessageEntity> = messageDao.listForSession(sessionId)

    suspend fun findSession(id: Long): ChatSessionEntity? = sessionDao.findById(id)

    /** Auto-title from the first user message if the session still has the default name. */
    suspend fun maybeAutoTitle(sessionId: Long, firstUserText: String) {
        val session = sessionDao.findById(sessionId) ?: return
        if (session.title != "New chat") return
        val title = firstUserText.trim().replace('\n', ' ').take(48).ifBlank { "New chat" }
        sessionDao.updateTitle(sessionId, title, currentTimeMillis())
    }
}
