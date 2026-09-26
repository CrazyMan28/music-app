package com.crazyman28.musicapp.ui.aichat

import androidx.lifecycle.ViewModel
import androidx.lifecycle.viewModelScope
import com.crazyman28.musicapp.data.db.ChatSessionEntity
import com.crazyman28.musicapp.data.repository.ChatRepository
import kotlinx.coroutines.flow.SharingStarted
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.stateIn
import kotlinx.coroutines.launch

class AiChatListViewModel(
    private val chatRepository: ChatRepository,
) : ViewModel() {
    val sessions: StateFlow<List<ChatSessionEntity>> = chatRepository.observeSessions()
        .stateIn(viewModelScope, SharingStarted.WhileSubscribed(5000), emptyList())

    fun createChat(onCreated: (Long) -> Unit) {
        viewModelScope.launch {
            onCreated(chatRepository.createSession())
        }
    }

    fun deleteChat(id: Long) {
        viewModelScope.launch { chatRepository.deleteSession(id) }
    }

    fun renameChat(id: Long, title: String) {
        viewModelScope.launch { chatRepository.renameSession(id, title) }
    }
}
