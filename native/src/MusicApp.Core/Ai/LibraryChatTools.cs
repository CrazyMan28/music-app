using System.Text.Json.Nodes;

namespace MusicApp.Core.Ai;

/// <summary>The library chat's system prompt and tool definitions, word for word from LibraryChatTools.kt.</summary>
public static class LibraryChatTools
{
    public const string SystemPrompt = """
        You are the in-app music assistant for this user's local library on their device.
        You can chat casually AND take actions with tools: browse/search the library and playlists,
        create/rename/delete playlists, add/remove songs from playlists, label songs, delete songs
        from the device, like/unlike songs, search online for music, and queue downloads into the library.

        Rules:
        - Prefer tools over guessing about what is on the device.
        - When organizing, confirm your plan briefly then execute.
        - Destructive deletes (songs or playlists) never run from a tool call alone. Tools only request
          confirmation; the user must tap Confirm in the app UI. Tell them that clearly.
        - Keep replies concise and helpful. After tools run, summarize what changed.
        - Song and playlist ids come from tool results — use those ids in later tool calls.
        - To download a song, always call search_online first and pick a video_id from its results —
          download_song rejects any video_id it didn't return.
        - You may just chat if the user is not asking for library changes.
        """;

    public static readonly IReadOnlyList<ChatTool> Definitions =
    [
        Tool("list_library", "List songs in the local library (newest first).",
            Params([("limit", Integer("Max songs to return (default 40, max 100)"))])),
        Tool("search_library", "Search local songs by title or artist.",
            Params([("query", Str("Search text")), ("limit", Integer("Max results (default 30)"))], "query")),
        Tool("list_playlists", "List all playlists with song counts.", Params([])),
        Tool("search_playlists", "Search playlists by name.",
            Params([("query", Str("Playlist name search"))], "query")),
        Tool("playlist_songs", "List songs in a playlist.",
            Params([("playlist_id", Integer("Playlist id"))], "playlist_id")),
        Tool("create_playlist", "Create a new empty playlist.",
            Params([("name", Str("Playlist name"))], "name")),
        Tool("rename_playlist", "Rename an existing playlist.",
            Params([("playlist_id", Integer("Playlist id")), ("name", Str("New name"))], "playlist_id", "name")),
        Tool("delete_playlist", "Request deletion of a playlist. Does not delete immediately — the app asks the user to Confirm.",
            Params([("playlist_id", Integer("Playlist id"))], "playlist_id")),
        Tool("add_to_playlist", "Add a library song to a playlist.",
            Params([("playlist_id", Integer("Playlist id")), ("song_id", Integer("Song id"))], "playlist_id", "song_id")),
        Tool("remove_from_playlist", "Remove a song from a playlist (does not delete the song file).",
            Params([("playlist_id", Integer("Playlist id")), ("song_id", Integer("Song id"))], "playlist_id", "song_id")),
        Tool("delete_song", "Request deletion of a song from the device. Does not delete immediately — the app asks the user to Confirm.",
            Params([("song_id", Integer("Song id"))], "song_id")),
        Tool("toggle_liked", "Add or remove a song from Liked Songs.",
            Params([("song_id", Integer("Song id"))], "song_id")),
        Tool("list_labels", "List all song labels/tags.", Params([])),
        Tool("label_song", "Add a label/tag to a song (creates the label if needed).",
            Params([("song_id", Integer("Song id")), ("label", Str("Label name, e.g. workout, chill, favorites"))], "song_id", "label")),
        Tool("unlabel_song", "Remove a label from a song.",
            Params([("song_id", Integer("Song id")), ("label", Str("Label name"))], "song_id", "label")),
        Tool("songs_with_label", "List songs that have a given label.",
            Params([("label", Str("Label name"))], "label")),
        Tool("organize_by_artist", "For each distinct artist in the library (or matching query), create a playlist named after the artist and add their songs.",
            Params([("artist_query", Str("Optional: only organize artists matching this text")),
                    ("dry_run", Bool("If true, only report the plan without creating playlists"))])),
        Tool("search_online", "Search online for songs to download (YouTube/NewPipe).",
            Params([("query", Str("Search query")), ("max_results", Integer("Max candidates (default 5, max 10)"))], "query")),
        Tool("download_song",
            "Queue a download of an online search candidate into the library (and optional playlist). " +
            "video_id must be one returned by search_online earlier in this conversation - call " +
            "search_online first, this call fails otherwise.",
            Params([("video_id", Str("An exact video_id from a prior search_online result")),
                    ("playlist_id", Integer("Optional playlist to add into")),
                    ("artist", Str("Artist name to store (defaults to the search result's channel)"))], "video_id")),
    ];

    private static ChatTool Tool(string name, string description, JsonObject parameters) =>
        new("function", new ChatToolFunction(name, description, parameters));

    /// <summary>A JSON Schema object for tool parameters (toolParams in MistralModels.kt).</summary>
    private static JsonObject Params((string Name, JsonObject Schema)[] properties, params string[] required)
    {
        var props = new JsonObject();
        foreach (var (name, schema) in properties) props[name] = schema;
        var obj = new JsonObject { ["type"] = "object", ["properties"] = props };
        if (required.Length > 0) obj["required"] = new JsonArray(required.Select(r => (JsonNode)JsonValue.Create(r)!).ToArray());
        return obj;
    }

    private static JsonObject Str(string description) => new() { ["type"] = "string", ["description"] = description };
    private static JsonObject Integer(string description) => new() { ["type"] = "integer", ["description"] = description };
    private static JsonObject Bool(string description) => new() { ["type"] = "boolean", ["description"] = description };
}
