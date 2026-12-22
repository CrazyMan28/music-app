using System.Text.Json.Nodes;

namespace MusicApp.Core.Tests.Sync;

/// <summary>
/// Vectors produced by the Kotlin sync protocol (syncprotocol/), the implementation the phone runs.
/// Regenerate with Fixtures/GoldenFixtureGenerator.kt.txt.
/// </summary>
internal static class Golden
{
    private static readonly Lazy<JsonObject> Root = new(() =>
        JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Sync", "Fixtures", "kotlin-golden.json")))!.AsObject());

    public static JsonArray Array(string name) => Root.Value[name]!.AsArray();
    public static JsonObject Object(string name) => Root.Value[name]!.AsObject();

    public static IEnumerable<object[]> Rows(string name) => Array(name).Select(n => new object[] { n!.ToJsonString() });
}
