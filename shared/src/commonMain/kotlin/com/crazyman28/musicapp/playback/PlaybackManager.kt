package com.crazyman28.musicapp.playback

import com.crazyman28.musicapp.data.db.SongEntity
import kotlinx.coroutines.flow.StateFlow

/** Controls playback and exposes its state. Android's actual runs it through Media3/ExoPlayer;
 * desktop's (Stage D) will use a JVM audio backend - see the project plan. */
interface PlaybackManager {
    val state: StateFlow<PlaybackUiState>

    /** Plays a specific song, using the surrounding list (e.g. a playlist) for next/previous. */
    fun playSong(songs: List<SongEntity>, startIndex: Int)

    /** Starts [songs] in shuffle mode from a random position. */
    fun playShuffled(songs: List<SongEntity>)

    /** Inserts [song] right after the current item (or starts playback if the queue is empty). */
    fun playNext(song: SongEntity)

    /** Appends [song] to the end of the queue. */
    fun addToQueue(song: SongEntity)
    fun removeFromQueue(index: Int)

    /** Removes every queued instance of [songId] (used when a song is deleted from the device). */
    fun removeSongEverywhere(songId: Long)
    fun skipToQueueIndex(index: Int)
    fun togglePlayPause()

    /**
     * Pauses, and stays paused even while a song is still loading (the sleep timer). Never starts
     * playback, so it can't be built on [togglePlayPause]: a loading song isn't "playing" yet.
     */
    fun pause()

    fun seekTo(positionMs: Long)
    fun skipNext()
    fun skipPrevious()
    fun toggleShuffle()

    /**
     * Cycles off -> repeat this song -> repeat the queue -> off. "Loop this song" comes first
     * because that's what a single tap on the loop button is expected to do.
     */
    fun cycleRepeatMode()

    /** Stops playback and clears the queue; the mini-player disappears. */
    fun stop()
}
