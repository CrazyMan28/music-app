package com.crazyman28.musicapp.ui.aichat

import androidx.lifecycle.SavedStateHandle
import androidx.lifecycle.ViewModel
import androidx.lifecycle.viewModelScope
import com.crazyman28.musicapp.data.ai.AiReadiness
import com.crazyman28.musicapp.data.ai.SongAi
import com.crazyman28.musicapp.data.aichat.LibraryChatAssistant
import com.crazyman28.musicapp.data.aichat.PendingLibraryConfirm
import com.crazyman28.musicapp.data.db.ChatMessageEntity
import com.crazyman28.musicapp.data.db.ChatSessionEntity
import com.crazyman28.musicapp.data.repository.ChatRepository
import com.crazyman28.musicapp.data.repository.PlaylistRepository
import com.crazyman28.musicapp.data.mistral.AiProviderMessages
import com.crazyman28.musicapp.data.settings.AiProvider
import com.crazyman28.musicapp.data.settings.AppPreferences
import com.crazyman28.musicapp.data.settings.SecurePrefs
import com.crazyman28.musicapp.ui.navigation.Destination
import com.crazyman28.musicapp.util.NetworkResult
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.SharingStarted
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.flow.stateIn
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch

data class AiChatUiState(
    val input: String = "",
    val sending: Boolean = false,
    val error: String? = null,
    val readiness: AiReadiness = AiReadiness.MissingKey(AiProvider.MISTRAL),
    val canSend: Boolean = false,
    val pendingConfirm: PendingLibraryConfirm? = null,
)

class AiChatViewModel(
    savedStateHandle: SavedStateHandle,
    private val chatRepository: ChatRepository,
    private val assistant: LibraryChatAssistant,
    private val songAi: SongAi,
    private val securePrefs: SecurePrefs,
    private val appPreferences: AppPreferences,
    private val playlistRepository: PlaylistRepository,
) : ViewModel() {
    val sessionId: Long = checkNotNull(savedStateHandle[Destination.AiChat.ARG_CHAT_ID])

    val session: StateFlow<ChatSessionEntity?> = chatRepository.observeSession(sessionId)
        .stateIn(viewModelScope, SharingStarted.WhileSubscribed(5000), null)

    val messages: StateFlow<List<ChatMessageEntity>> = chatRepository.observeMessages(sessionId)
        .stateIn(viewModelScope, SharingStarted.WhileSubscribed(5000), emptyList())

    private val _ui = MutableStateFlow(AiChatUiState())
    val uiState: StateFlow<AiChatUiState> = _ui.asStateFlow()

    init {
        refreshReadiness()
        viewModelScope.launch {
            songAi.readinessUpdates().collect { refreshReadiness() }
        }
        savedStateHandle.get<String>(Destination.AiChat.ARG_PROMPT)
            ?.takeIf { it.isNotBlank() }
            ?.let { draft ->
                _ui.update { it.copy(input = draft.take(MAX_INPUT)) }
                refreshReadiness()
            }
    }

    fun onInputChanged(value: String) {
        _ui.update { it.copy(input = value.take(MAX_INPUT), error = null) }
        refreshReadiness()
    }

    fun refreshReadiness() {
        // Library chat needs the cloud engine's provider (it uses tool calling), whatever the
        // engine is set to. On-device models still work via Discover songs.
        val readiness = SongAi.cloudReadiness(appPreferences.aiProvider.value, securePrefs)
        val canSend = readiness is AiReadiness.Ready &&
            _ui.value.input.isNotBlank() &&
            !_ui.value.sending
        _ui.update { it.copy(readiness = readiness, canSend = canSend) }
    }

    fun send() {
        val text = _ui.value.input.trim()
        if (text.isEmpty() || _ui.value.sending) return
        if (_ui.value.readiness !is AiReadiness.Ready) {
            _ui.update { it.copy(error = AiProviderMessages.notConfigured(appPreferences.aiProvider.value)) }
            return
        }
        viewModelScope.launch {
            _ui.update { it.copy(sending = true, error = null, input = "", canSend = false, pendingConfirm = null) }
            when (val result = assistant.sendUserMessage(sessionId, text)) {
                is NetworkResult.Success -> _ui.update {
                    it.copy(sending = false, pendingConfirm = result.data.pendingConfirm)
                }
                is NetworkResult.Error -> _ui.update {
                    // User row was rolled back on first-call failure, so restore the draft.
                    it.copy(sending = false, error = result.message, input = text)
                }
                is NetworkResult.Loading -> _ui.update { it.copy(sending = false) }
            }
            refreshReadiness()
        }
    }

    fun dismissPendingConfirm() = _ui.update { it.copy(pendingConfirm = null) }

    /** Explicit user tap — the only path that actually deletes. */
    fun confirmPendingDelete() {
        val pending = _ui.value.pendingConfirm ?: return
        viewModelScope.launch {
            val summary = try {
                when (pending) {
                    is PendingLibraryConfirm.DeleteSong -> {
                        val song = playlistRepository.allSongs().first().firstOrNull { it.id == pending.targetId }
                            ?: error("Song not found.")
                        playlistRepository.deleteSongAndFile(song)
                        "Deleted “${song.title}” from this device."
                    }
                    is PendingLibraryConfirm.DeletePlaylist -> {
                        playlistRepository.deletePlaylist(pending.targetId)
                        "Deleted playlist “${pending.label}”."
                    }
                }
            } catch (t: Throwable) {
                _ui.update { it.copy(error = t.message ?: "Couldn't delete.", pendingConfirm = null) }
                return@launch
            }
            chatRepository.appendMessage(sessionId, role = "assistant", content = summary)
            _ui.update { it.copy(pendingConfirm = null) }
        }
    }

    fun clearError() = _ui.update { it.copy(error = null) }

    fun visibleMessages(all: List<ChatMessageEntity>): List<VisibleChatMessage> {
        val out = ArrayList<VisibleChatMessage>(all.size)
        for (msg in all) {
            when (msg.role) {
                "user" -> out += VisibleChatMessage.User(msg.id, msg.content)
                "assistant" -> {
                    val text = msg.content.trim()
                    val tools = msg.toolCallsJson != null
                    if (text.isNotEmpty()) {
                        out += VisibleChatMessage.Assistant(msg.id, text, usedTools = tools)
                    } else if (tools) {
                        out += VisibleChatMessage.ToolActivity(msg.id, "Working with your library…")
                    }
                }
                "tool" -> {
                    val name = msg.toolName?.replace('_', ' ').orEmpty()
                    if (name.isNotEmpty()) {
                        out += VisibleChatMessage.ToolActivity(msg.id, name.replaceFirstChar { it.uppercase() })
                    }
                }
            }
        }
        return out
    }

    companion object {
        const val MAX_INPUT = 2000
    }
}

sealed interface VisibleChatMessage {
    val id: Long

    data class User(override val id: Long, val text: String) : VisibleChatMessage
    data class Assistant(override val id: Long, val text: String, val usedTools: Boolean) : VisibleChatMessage
    data class ToolActivity(override val id: Long, val label: String) : VisibleChatMessage
}
