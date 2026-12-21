package com.crazyman28.musicapp.desktop.shell

import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.size
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.semantics.SemanticsActions
import androidx.compose.ui.test.assertIsSelected
import androidx.compose.ui.test.junit4.createComposeRule
import androidx.compose.ui.test.onNodeWithContentDescription
import androidx.compose.ui.test.onNodeWithText
import androidx.compose.ui.test.performClick
import androidx.compose.ui.test.performSemanticsAction
import androidx.compose.ui.unit.dp
import com.crazyman28.musicapp.data.db.SongEntity
import com.crazyman28.musicapp.desktop.drop.DROP_OVERLAY_TITLE
import com.crazyman28.musicapp.desktop.drop.DropOverlay
import com.crazyman28.musicapp.playback.PlaybackUiState
import com.crazyman28.musicapp.ui.common.TextInputFocus
import com.crazyman28.musicapp.ui.components.SearchField
import com.crazyman28.musicapp.ui.navigation.Destination
import com.crazyman28.musicapp.ui.shell.AdaptiveShellLayout
import com.crazyman28.musicapp.ui.shell.DesktopPlayerBar
import com.crazyman28.musicapp.ui.shell.QueuePanel
import com.crazyman28.musicapp.ui.shell.SearchFocusSignal
import com.crazyman28.musicapp.ui.shell.SideNavigation
import com.crazyman28.musicapp.ui.theme.AccentOption
import com.crazyman28.musicapp.ui.theme.MusicAppTheme
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertTrue
import org.junit.Rule
import org.junit.Test

class DesktopShellComponentsTest {
    @get:Rule
    val compose = createComposeRule()

    private fun setContent(content: @Composable () -> Unit) = compose.setContent {
        MusicAppTheme(accent = AccentOption.Violet, darkTheme = true, content = content)
    }

    private val song = SongEntity(id = 7, title = "Voyager", artist = "Daft Punk", sourceVideoId = "abcdefghijk", localUri = "file:///x.m4a", durationMs = 227_000, addedAt = 1, sourceFormat = "m4a")
    private val playing = PlaybackUiState(
        connected = true, songId = 7, title = "Voyager", artist = "Daft Punk", isPlaying = true,
        positionMs = 30_000, durationMs = 227_000, queue = listOf(song, song.copy(id = 8, title = "Digital Love")), currentIndex = 0,
    )

    @Test
    fun `the pc layout is used only on the desktop and only when the window is wide`() {
        var width by mutableStateOf(1000.dp)
        var enabled by mutableStateOf(true)
        setContent {
            Box(Modifier.size(width, 700.dp)) {
                AdaptiveShellLayout(wideEnabled = enabled, wide = { Text("wide") }, compact = { Text("compact") })
            }
        }
        compose.onNodeWithText("wide").assertExists()
        width = 500.dp
        compose.onNodeWithText("compact").assertExists()
        compose.onNodeWithText("wide").assertDoesNotExist()
        width = 1000.dp
        enabled = false
        compose.onNodeWithText("compact").assertExists()
    }

    @Test
    fun `the sidebar lists the sections and reports a pick`() {
        val picked = mutableListOf<String>()
        var sync = 0
        setContent {
            SideNavigation(selectedRoute = Destination.Library.route, onSelect = { picked += it.label }, onOpenSync = { sync++ }, onToggleMiniPlayer = {})
        }
        listOf("Library", "Search", "AI", "Settings", "Sync", "Mini player").forEach { compose.onNodeWithText(it).assertExists() }
        compose.onNodeWithText("Library").assertIsSelected()
        compose.onNodeWithText("Search").performClick()
        compose.onNodeWithText("Sync").performClick()
        assertEquals(listOf("Search"), picked)
        assertEquals(1, sync)
    }

    @Test
    fun `the player bar shows the song and its controls work`() {
        val calls = mutableListOf<String>()
        var volume = 80
        setContent {
            DesktopPlayerBar(
                state = playing, volume = volume,
                onTogglePlay = { calls += "toggle" }, onNext = { calls += "next" }, onPrevious = { calls += "previous" },
                onSeek = { calls += "seek:$it" }, onVolumeChange = { volume = it; calls += "volume:$it" },
                onToggleShuffle = { calls += "shuffle" }, onCycleRepeat = { calls += "repeat" },
                onToggleQueue = { calls += "queue" }, onExpand = { calls += "expand" }, onToggleMiniPlayer = { calls += "mini" },
            )
        }
        compose.onNodeWithText("Voyager").assertExists()
        compose.onNodeWithText("Daft Punk").assertExists()
        compose.onNodeWithContentDescription("Pause").performClick()
        compose.onNodeWithContentDescription("Next song").performClick()
        compose.onNodeWithContentDescription("Previous song").performClick()
        compose.onNodeWithContentDescription("Queue").performClick()
        compose.onNodeWithContentDescription("Mini player").performClick()
        compose.onNodeWithContentDescription("Volume").performSemanticsAction(SemanticsActions.SetProgress) { it(25f) }
        assertEquals(listOf("toggle", "next", "previous", "queue", "mini", "volume:25"), calls)
    }

    @Test
    fun `the player bar has no volume slider when the player has no volume`() {
        setContent {
            DesktopPlayerBar(
                state = playing, volume = null, onTogglePlay = {}, onNext = {}, onPrevious = {}, onSeek = {}, onVolumeChange = {},
                onToggleShuffle = {}, onCycleRepeat = {}, onToggleQueue = {}, onExpand = {}, onToggleMiniPlayer = null,
            )
        }
        compose.onNodeWithContentDescription("Volume").assertDoesNotExist()
        compose.onNodeWithContentDescription("Mini player").assertDoesNotExist()
    }

    @Test
    fun `the queue panel lists what is up next`() {
        val removed = mutableListOf<Int>()
        setContent { QueuePanel(state = playing, onPlayIndex = {}, onRemoveIndex = { removed += it }, onClose = {}) }
        compose.onNodeWithText("Up next").assertExists()
        compose.onNodeWithText("Digital Love").assertExists()
        compose.onNodeWithContentDescription("Remove Digital Love from queue").performClick()
        assertEquals(listOf(1), removed)
    }

    @Test
    fun `the mini player shows the song and controls playback`() {
        val calls = mutableListOf<String>()
        setContent {
            MiniPlayerContent(
                state = playing, onTogglePlay = { calls += "toggle" }, onNext = { calls += "next" }, onPrevious = { calls += "previous" },
                onSeek = {}, onShowMainWindow = { calls += "show" }, onClose = { calls += "close" },
            )
        }
        compose.onNodeWithText("Voyager").assertExists()
        compose.onNodeWithContentDescription("Pause").performClick()
        compose.onNodeWithContentDescription("Next song").performClick()
        compose.onNodeWithContentDescription("Previous song").performClick()
        compose.onNodeWithContentDescription("Open MusicApp").performClick()
        compose.onNodeWithContentDescription("Close mini player").performClick()
        assertEquals(listOf("toggle", "next", "previous", "show", "close"), calls)
    }

    @Test
    fun `the drop overlay appears only while dragging`() {
        var visible by mutableStateOf(false)
        setContent { DropOverlay(visible = visible) }
        compose.onNodeWithText(DROP_OVERLAY_TITLE).assertDoesNotExist()
        visible = true
        compose.onNodeWithText(DROP_OVERLAY_TITLE).assertExists()
    }

    @Test
    fun `a focused text field is reported so shortcuts leave typing alone`() {
        val focus = FocusRequester()
        setContent {
            Column { SearchField(value = "", onValueChange = {}, onSearch = {}, focusRequester = focus) }
        }
        assertFalse(TextInputFocus.isActive)
        compose.runOnIdle { focus.requestFocus() }
        compose.waitForIdle()
        assertTrue(TextInputFocus.isActive)
        compose.runOnIdle { focus.freeFocus() }
    }

    @Test
    fun `a search focus request is consumed exactly once`() {
        val signal = SearchFocusSignal()
        assertFalse(signal.consume())
        signal.request()
        assertTrue(signal.consume())
        assertFalse(signal.consume())
    }
}
