package com.crazyman28.musicapp.di

import android.content.Context
import androidx.room.Room
import com.crazyman28.musicapp.data.db.AppDatabase
import com.crazyman28.musicapp.data.db.PlaylistDao
import com.crazyman28.musicapp.data.db.PlaylistSongCrossRefDao
import com.crazyman28.musicapp.data.db.SongDao
import dagger.Module
import dagger.Provides
import dagger.hilt.InstallIn
import dagger.hilt.android.qualifiers.ApplicationContext
import dagger.hilt.components.SingletonComponent
import javax.inject.Singleton

@Module
@InstallIn(SingletonComponent::class)
object DatabaseModule {

    @Provides
    @Singleton
    fun provideAppDatabase(@ApplicationContext context: Context): AppDatabase =
        Room.databaseBuilder(context, AppDatabase::class.java, "music-app.db").build()

    @Provides
    fun provideSongDao(db: AppDatabase): SongDao = db.songDao()

    @Provides
    fun providePlaylistDao(db: AppDatabase): PlaylistDao = db.playlistDao()

    @Provides
    fun providePlaylistSongCrossRefDao(db: AppDatabase): PlaylistSongCrossRefDao =
        db.playlistSongCrossRefDao()
}
