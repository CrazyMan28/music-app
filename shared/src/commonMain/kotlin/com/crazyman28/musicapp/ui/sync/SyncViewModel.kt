package com.crazyman28.musicapp.ui.sync

import androidx.lifecycle.ViewModel
import androidx.lifecycle.viewModelScope
import com.crazyman28.musicapp.data.settings.AppPreferences
import com.crazyman28.musicapp.data.sync.ConnectResult
import com.crazyman28.musicapp.data.sync.SyncConnectionInfo
import com.crazyman28.musicapp.data.sync.SyncController
import com.crazyman28.musicapp.data.sync.SyncStatus
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch

/** The "connect to a host" form: what was typed or scanned, whether pairing is running, and why it failed. */
data class ConnectFormState(
    val linkText: String = "",
    val connecting: Boolean = false,
    val error: String? = null,
) {
    val canConnect: Boolean get() = linkText.isNotBlank() && !connecting
}

class SyncViewModel(
    private val controller: SyncController,
    private val appPreferences: AppPreferences,
) : ViewModel() {

    val connection: StateFlow<SyncConnectionInfo?> = controller.connection
    val status: StateFlow<SyncStatus> = controller.status
    val supportsWifiOnly: Boolean = controller.supportsWifiOnly
    val wifiOnly: StateFlow<Boolean> = appPreferences.syncWifiOnly
    val autoSync: StateFlow<Boolean> = appPreferences.syncAuto

    private val _form = MutableStateFlow(ConnectFormState())
    val form: StateFlow<ConnectFormState> = _form.asStateFlow()

    fun onLinkChanged(text: String) = _form.update { it.copy(linkText = text, error = null) }

    /** Pairs with whatever is in the text field (a pasted link). */
    fun connectFromField() = connect(_form.value.linkText)

    /** Pairs with the contents of a scanned QR code, without the user having to press anything else. */
    fun connectFromScan(scanned: String) {
        _form.update { it.copy(linkText = scanned) }
        connect(scanned)
    }

    fun onScanFailed(message: String) = _form.update { it.copy(error = message) }

    private fun connect(linkText: String) {
        if (_form.value.connecting) return
        _form.update { it.copy(connecting = true, error = null) }
        viewModelScope.launch {
            when (val result = controller.connect(linkText)) {
                is ConnectResult.Connected -> _form.value = ConnectFormState()
                is ConnectResult.Failed -> _form.update { it.copy(connecting = false, error = result.message) }
            }
        }
    }

    fun syncNow() = controller.syncNow()

    fun disconnect() {
        viewModelScope.launch { controller.disconnect() }
    }

    fun setWifiOnly(enabled: Boolean) = appPreferences.setSyncWifiOnly(enabled)

    fun setAutoSync(enabled: Boolean) = appPreferences.setSyncAuto(enabled)
}
