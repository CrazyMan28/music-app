package com.crazyman28.musicapp.ui.artist

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.aspectRatio
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.statusBarsPadding
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.lazy.rememberLazyListState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.rounded.AutoAwesome
import androidx.compose.material.icons.rounded.Person
import androidx.compose.material.icons.rounded.PlayArrow
import androidx.compose.material.icons.rounded.Search
import androidx.compose.material.icons.rounded.Shuffle
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.shadow
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.semantics.heading
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.hilt.navigation.compose.hiltViewModel
import androidx.lifecycle.SavedStateHandle
import androidx.lifecycle.ViewModel
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import androidx.lifecycle.viewModelScope
import com.crazyman28.musicapp.data.db.SongEntity
import com.crazyman28.musicapp.ui.common.displayTitle
import com.crazyman28.musicapp.data.repository.PlaylistRepository
import com.crazyman28.musicapp.playback.PlaybackManager
import com.crazyman28.musicapp.playback.PlaybackUiState
import com.crazyman28.musicapp.ui.common.SongActionsHost
import com.crazyman28.musicapp.ui.common.SongActionsViewModel
import com.crazyman28.musicapp.ui.components.Artwork
import com.crazyman28.musicapp.ui.components.DetailTopBar
import com.crazyman28.musicapp.ui.components.EmptyState
import com.crazyman28.musicapp.ui.components.GradientButton
import com.crazyman28.musicapp.ui.components.SectionHeader
import com.crazyman28.musicapp.ui.components.SkeletonList
import com.crazyman28.musicapp.ui.components.SongRow
import com.crazyman28.musicapp.ui.components.SuggestionPill
import com.crazyman28.musicapp.ui.components.TonalButton
import com.crazyman28.musicapp.ui.components.accentGlow
import com.crazyman28.musicapp.ui.components.formatDuration
import com.crazyman28.musicapp.ui.components.rememberArtworkColor
import com.crazyman28.musicapp.ui.components.songCountLabel
import com.crazyman28.musicapp.ui.navigation.Destination
import com.crazyman28.musicapp.ui.playlist.rememberCollapsedFraction
import com.crazyman28.musicapp.ui.shell.LocalAppNavigator
import com.crazyman28.musicapp.ui.shell.LocalBottomChromePadding
import com.crazyman28.musicapp.ui.theme.EyebrowStyle
import com.crazyman28.musicapp.ui.theme.MusicTheme
import com.crazyman28.musicapp.ui.theme.Spacing
import dagger.hilt.android.lifecycle.HiltViewModel
import javax.inject.Inject
import kotlinx.coroutines.flow.SharingStarted
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.map
import kotlinx.coroutines.flow.stateIn

@HiltViewModel
class ArtistViewModel @Inject constructor(
    savedStateHandle: SavedStateHandle,
    playlistRepository: PlaylistRepository,
    private val playbackManager: PlaybackManager,
) : ViewModel() {

    val artistName: String = savedStateHandle.get<String>(Destination.Artist.ARG_NAME).orEmpty()

    /** Songs in the library by this artist (case-insensitive match), newest first. */
    val songs: StateFlow<List<SongEntity>?> = playlistRepository.allSongs()
        .map { all -> all.filter { it.artist.trim().equals(artistName.trim(), ignoreCase = true) } }
        .stateIn(viewModelScope, SharingStarted.WhileSubscribed(5000), null)

    val playback: StateFlow<PlaybackUiState> = playbackManager.state

    fun play(song: SongEntity) {
        val list = songs.value.orEmpty()
        playbackManager.playSong(list, list.indexOfFirst { it.id == song.id }.coerceAtLeast(0))
    }

    fun playAll() = playbackManager.playSong(songs.value.orEmpty(), 0)
    fun shuffle() = playbackManager.playShuffled(songs.value.orEmpty())
}

@Composable
fun ArtistScreen(
    onBack: () -> Unit,
    modifier: Modifier = Modifier,
    viewModel: ArtistViewModel = hiltViewModel(),
    songActionsViewModel: SongActionsViewModel = hiltViewModel(),
) {
    val navigator = LocalAppNavigator.current
    val songs by viewModel.songs.collectAsStateWithLifecycle()
    val playback by viewModel.playback.collectAsStateWithLifecycle()
    val listState = rememberLazyListState()
    val collapsed by rememberCollapsedFraction(listState)
    var actionSong by remember { mutableStateOf<SongEntity?>(null) }
    val name = viewModel.artistName
    val colors = MusicTheme.colors
    val heroArt = songs?.firstNotNullOfOrNull { it.thumbnailUrl }
    val tint = rememberArtworkColor(heroArt, colors.accent)

    Box(modifier.fillMaxSize()) {
        LazyColumn(
            state = listState,
            modifier = Modifier.fillMaxSize(),
            contentPadding = PaddingValues(bottom = LocalBottomChromePadding.current + Spacing.xl),
        ) {
            item(key = "hero") {
                Column(
                    Modifier
                        .fillMaxWidth()
                        .accentGlow(tint.copy(alpha = 0.5f), centerFraction = Offset(0.5f, 0.2f))
                        .statusBarsPadding()
                        .padding(top = 56.dp, start = Spacing.gutter, end = Spacing.gutter, bottom = Spacing.md),
                    horizontalAlignment = Alignment.CenterHorizontally,
                ) {
                    Artwork(
                        url = heroArt,
                        seed = name,
                        shape = CircleShape,
                        modifier = Modifier
                            .fillMaxWidth(0.5f)
                            .widthIn(max = 220.dp)
                            .aspectRatio(1f)
                            .shadow(32.dp, CircleShape, spotColor = tint, ambientColor = tint),
                    )
                    Spacer(Modifier.height(Spacing.xl))
                    Text("ARTIST", style = EyebrowStyle, color = colors.textMedium)
                    Text(
                        name.ifBlank { "Unknown artist" },
                        style = MaterialTheme.typography.displaySmall,
                        color = colors.textHigh,
                        textAlign = TextAlign.Center,
                        maxLines = 2,
                        overflow = TextOverflow.Ellipsis,
                        modifier = Modifier.semantics { heading() },
                    )
                    songs?.let { list ->
                        val total = list.sumOf { it.durationMs }
                        Text(
                            "${songCountLabel(list.size)} in your library" + if (total > 0) " · ${formatDuration(total)}" else "",
                            style = MaterialTheme.typography.bodyMedium,
                            color = colors.textMedium,
                        )
                    }
                    if (!songs.isNullOrEmpty()) {
                        Spacer(Modifier.height(Spacing.xl))
                        Row(Modifier.widthIn(max = 480.dp).fillMaxWidth(), horizontalArrangement = Arrangement.spacedBy(Spacing.md)) {
                            GradientButton(text = "Play", icon = Icons.Rounded.PlayArrow, onClick = viewModel::playAll, modifier = Modifier.weight(1f))
                            TonalButton(text = "Shuffle", icon = Icons.Rounded.Shuffle, onClick = viewModel::shuffle, modifier = Modifier.weight(1f))
                        }
                    }
                }
            }
            val list = songs
            when {
                list == null -> item(key = "loading") { SkeletonList(count = 4) }
                list.isEmpty() -> item(key = "empty") {
                    EmptyState(icon = Icons.Rounded.Person, title = "No songs by $name", message = "Nothing from this artist is downloaded yet.", compact = true)
                }
                else -> {
                    item(key = "songs-header") { SectionHeader(title = "Songs") }
                    items(list, key = { it.id }) { song ->
                        SongRow(
                            title = song.displayTitle,
                            subtitle = song.artist.ifBlank { "Unknown artist" },
                            artworkUrl = song.thumbnailUrl,
                            meta = song.durationMs.takeIf { it > 0 }?.let(::formatDuration),
                            isCurrent = song.id == playback.songId,
                            isPlaying = playback.isPlaying,
                            onClick = { viewModel.play(song) },
                            onLongClick = { actionSong = song },
                            onMoreClick = { actionSong = song },
                            modifier = Modifier.animateItem(),
                        )
                    }
                }
            }
            item(key = "more") {
                SectionHeader(title = "Find more", subtitle = "Discover beyond your downloads")
                Row(
                    Modifier.fillMaxWidth().padding(horizontal = Spacing.gutter),
                    horizontalArrangement = Arrangement.spacedBy(Spacing.sm),
                ) {
                    SuggestionPill(label = "More by artist", icon = Icons.Rounded.Search, onClick = { navigator.openSearch(name) }, modifier = Modifier.weight(1f))
                    SuggestionPill(label = "Similar artists", icon = Icons.Rounded.AutoAwesome, onClick = { navigator.openAi("Songs by artists similar to $name") }, modifier = Modifier.weight(1f))
                }
            }
        }
        DetailTopBar(title = name, collapsedFraction = collapsed, onBack = onBack)
    }

    SongActionsHost(
        viewModel = songActionsViewModel,
        song = actionSong,
        onDismiss = { actionSong = null },
    )
}
