package com.crazyman28.musicapp.ui.common

import android.content.Intent
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.rounded.DriveFileMove
import androidx.compose.material.icons.automirrored.rounded.PlaylistAdd
import androidx.compose.material.icons.automirrored.rounded.QueueMusic
import androidx.compose.material.icons.rounded.DeleteOutline
import androidx.compose.material.icons.rounded.Favorite
import androidx.compose.material.icons.rounded.FavoriteBorder
import androidx.compose.material.icons.rounded.Person
import androidx.compose.material.icons.rounded.PlayArrow
import androidx.compose.material.icons.rounded.RemoveCircleOutline
import androidx.compose.material.icons.rounded.Share
import androidx.compose.material.icons.rounded.SkipNext
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.platform.LocalContext
import androidx.hilt.navigation.compose.hiltViewModel
import androidx.lifecycle.ViewModel
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import androidx.lifecycle.viewModelScope
import com.crazyman28.musicapp.data.db.SongEntity
import com.crazyman28.musicapp.data.model.PlaylistSummary
import com.crazyman28.musicapp.data.repository.PlaylistRepository
import com.crazyman28.musicapp.playback.PlaybackManager
import com.crazyman28.musicapp.ui.components.ActionSheet
import com.crazyman28.musicapp.ui.components.ConfirmDialog
import com.crazyman28.musicapp.ui.components.PlaylistPickerSheet
import com.crazyman28.musicapp.ui.components.SheetAction
import com.crazyman28.musicapp.ui.shell.LocalAppNavigator
import com.crazyman28.musicapp.ui.shell.LocalSnackbarHost
import dagger.hilt.android.lifecycle.HiltViewModel
import javax.inject.Inject
import kotlinx.coroutines.channels.Channel
import kotlinx.coroutines.flow.SharingStarted
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.receiveAsFlow
import kotlinx.coroutines.flow.stateIn
import kotlinx.coroutines.launch

@HiltViewModel
class SongActionsViewModel @Inject constructor(
    private val playlistRepository: PlaylistRepository,
    private val playbackManager: PlaybackManager,
) : ViewModel() {

    val playlists: StateFlow<List<PlaylistSummary>> = playlistRepository.playlistSummaries()
        .stateIn(viewModelScope, SharingStarted.WhileSubscribed(5000), emptyList())

    val likedIds: StateFlow<Set<Long>> = playlistRepository.likedSongIds()
        .stateIn(viewModelScope, SharingStarted.WhileSubscribed(5000), emptySet())

    private val _messages = Channel<String>(Channel.BUFFERED)
    val messages = _messages.receiveAsFlow()

    fun playlistIdsFlow(songId: Long) = playlistRepository.playlistIdsForSong(songId)

    fun playNow(song: SongEntity) = playbackManager.playSong(listOf(song), 0)

    fun playNext(song: SongEntity) {
        playbackManager.playNext(song)
        _messages.trySend("Playing “${song.displayTitle}” next")
    }

    fun addToQueue(song: SongEntity) {
        playbackManager.addToQueue(song)
        _messages.trySend("Added to queue")
    }

    fun toggleLike(song: SongEntity) = viewModelScope.launch {
        val liked = playlistRepository.toggleLiked(song.id)
        _messages.send(if (liked) "Added to Liked Songs" else "Removed from Liked Songs")
    }

    fun addToPlaylist(song: SongEntity, playlist: PlaylistSummary) = viewModelScope.launch {
        playlistRepository.addSongToPlaylist(playlist.id, song.id)
        _messages.send("Added to ${playlist.name}")
    }

    fun createPlaylistAndAdd(song: SongEntity, name: String) = viewModelScope.launch {
        val id = playlistRepository.createPlaylist(name)
        playlistRepository.addSongToPlaylist(id, song.id)
        _messages.send("Created “$name” and added the song")
    }

    fun moveToPlaylist(song: SongEntity, fromPlaylistId: Long, to: PlaylistSummary) = viewModelScope.launch {
        playlistRepository.moveSong(fromPlaylistId, to.id, song.id)
        _messages.send("Moved to ${to.name}")
    }

    fun createPlaylistAndMove(song: SongEntity, fromPlaylistId: Long, name: String) = viewModelScope.launch {
        val id = playlistRepository.createPlaylist(name)
        playlistRepository.moveSong(fromPlaylistId, id, song.id)
        _messages.send("Moved to “$name”")
    }

    fun removeFromPlaylist(song: SongEntity, playlistId: Long, playlistName: String?) = viewModelScope.launch {
        playlistRepository.removeSongFromPlaylist(playlistId, song.id)
        _messages.send(if (playlistName != null) "Removed from $playlistName" else "Removed from playlist")
    }

    fun deleteFromDevice(song: SongEntity) = viewModelScope.launch {
        playbackManager.removeSongEverywhere(song.id)
        playlistRepository.deleteSongAndFile(song)
        _messages.send("Deleted “${song.displayTitle}”")
    }
}

private enum class PickerMode { ADD, MOVE }

/**
 * Hosts the long-press / overflow menu for a song, plus the follow-up playlist picker and delete
 * confirmation. Pass [contextPlaylistId] when the song is shown inside a playlist to get
 * "Move to playlist" and "Remove from this playlist".
 */
@Composable
fun SongActionsHost(
    song: SongEntity?,
    onDismiss: () -> Unit,
    contextPlaylistId: Long? = null,
    contextPlaylistName: String? = null,
    viewModel: SongActionsViewModel = hiltViewModel(),
) {
    val context = LocalContext.current
    val navigator = LocalAppNavigator.current
    val snackbar = LocalSnackbarHost.current
    val playlists by viewModel.playlists.collectAsStateWithLifecycle()
    val likedIds by viewModel.likedIds.collectAsStateWithLifecycle()
    var pickerFor by remember { mutableStateOf<Pair<SongEntity, PickerMode>?>(null) }
    var confirmDelete by remember { mutableStateOf<SongEntity?>(null) }

    LaunchedEffect(viewModel) {
        viewModel.messages.collect { snackbar.showSnackbar(it) }
    }

    if (song != null) {
        val liked = song.id in likedIds
        val artist = song.artist.ifBlank { "Unknown artist" }
        val actions = buildList {
            add(SheetAction("Play now", Icons.Rounded.PlayArrow) { viewModel.playNow(song) })
            add(SheetAction("Play next", Icons.Rounded.SkipNext) { viewModel.playNext(song) })
            add(SheetAction("Add to queue", Icons.AutoMirrored.Rounded.QueueMusic) { viewModel.addToQueue(song) })
            add(
                SheetAction(if (liked) "Remove from Liked Songs" else "Add to Liked Songs", if (liked) Icons.Rounded.Favorite else Icons.Rounded.FavoriteBorder) {
                    viewModel.toggleLike(song)
                },
            )
            add(SheetAction("Add to playlist", Icons.AutoMirrored.Rounded.PlaylistAdd) { pickerFor = song to PickerMode.ADD })
            if (contextPlaylistId != null) {
                add(SheetAction("Move to another playlist", Icons.AutoMirrored.Rounded.DriveFileMove) { pickerFor = song to PickerMode.MOVE })
                add(SheetAction("Remove from this playlist", Icons.Rounded.RemoveCircleOutline) {
                    viewModel.removeFromPlaylist(song, contextPlaylistId, contextPlaylistName)
                })
            }
            if (song.artist.isNotBlank()) {
                add(SheetAction("Go to artist", Icons.Rounded.Person) { navigator.openArtist(song.artist) })
            }
            add(SheetAction("Share", Icons.Rounded.Share) {
                val text = "${song.displayTitle} - $artist\nhttps://youtu.be/${song.sourceVideoId}"
                val intent = Intent(Intent.ACTION_SEND).setType("text/plain").putExtra(Intent.EXTRA_TEXT, text)
                context.startActivity(Intent.createChooser(intent, "Share song"))
            })
            add(SheetAction("Delete from device", Icons.Rounded.DeleteOutline, destructive = true) { confirmDelete = song })
        }
        ActionSheet(
            title = song.displayTitle,
            subtitle = artist,
            artworkUrl = song.thumbnailUrl,
            actions = actions,
            onDismiss = onDismiss,
        )
    }

    pickerFor?.let { (target, mode) ->
        val inPlaylists by remember(target.id) { viewModel.playlistIdsFlow(target.id) }.collectAsStateWithLifecycle(emptySet())
        PlaylistPickerSheet(
            title = if (mode == PickerMode.MOVE) "Move to playlist" else "Add to playlist",
            playlists = playlists,
            excludeIds = setOfNotNull(contextPlaylistId.takeIf { mode == PickerMode.MOVE }),
            checkedIds = inPlaylists,
            onPick = { playlist ->
                if (mode == PickerMode.MOVE && contextPlaylistId != null) viewModel.moveToPlaylist(target, contextPlaylistId, playlist)
                else viewModel.addToPlaylist(target, playlist)
            },
            onCreateAndPick = { name ->
                if (mode == PickerMode.MOVE && contextPlaylistId != null) viewModel.createPlaylistAndMove(target, contextPlaylistId, name)
                else viewModel.createPlaylistAndAdd(target, name)
            },
            onDismiss = { pickerFor = null },
        )
    }

    confirmDelete?.let { target ->
        ConfirmDialog(
            title = "Delete song?",
            message = "“${target.title}” will be removed from your library, every playlist, and this device's storage.",
            confirmLabel = "Delete",
            onConfirm = {
                confirmDelete = null
                viewModel.deleteFromDevice(target)
            },
            onDismiss = { confirmDelete = null },
        )
    }
}
