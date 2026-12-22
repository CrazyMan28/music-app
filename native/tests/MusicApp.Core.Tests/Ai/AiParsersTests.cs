using MusicApp.Core.Ai;

namespace MusicApp.Core.Tests.Ai;

// Ported from MistralQueryParserTest.kt, MistralRecommendationParserTest.kt and AiModelListsTest.kt.
public sealed class SongQueryParserTests
{
    [Fact]
    public void Parses_clean_json()
    {
        var result = SongQueryParser.Parse("""{"title":"Blinding Lights","artist":"The Weeknd","alternates":[],"search_query":"Blinding Lights The Weeknd"}""");

        Assert.Equal("Blinding Lights", result?.Title);
        Assert.Equal("The Weeknd", result?.Artist);
        Assert.Equal("Blinding Lights The Weeknd", result?.SearchQuery);
    }

    [Fact]
    public void Parses_json_wrapped_in_prose()
    {
        var result = SongQueryParser.Parse("Sure, here you go:\n{\"title\":\"Blinding Lights\",\"artist\":\"The Weeknd\",\"alternates\":[]}\nHope that helps!");
        Assert.Equal("Blinding Lights", result?.Title);
    }

    [Theory]
    [InlineData("""{"artist":"The Weeknd"}""")]
    [InlineData("""{"title":"   ","artist":"The Weeknd"}""")]
    [InlineData("not json at all")]
    [InlineData("[1,2]")]
    public void No_usable_title_is_null(string raw) => Assert.Null(SongQueryParser.Parse(raw));

    [Fact]
    public void Alternates_given_as_a_bare_string_become_one_alternate()
    {
        var result = SongQueryParser.Parse("""{"title":"Blinding Lights","artist":"","alternates":"Save Your Tears"}""");
        Assert.Equal(new SongAlternate("Save Your Tears", ""), Assert.Single(result!.Alternates));
    }

    [Fact]
    public void Alternates_are_capped_at_three_and_blank_ones_dropped()
    {
        var result = SongQueryParser.Parse("""
            {"title":"A","artist":"B","alternates":[
              {"title":"1","artist":""},{"title":"","artist":"x"},{"title":"2","artist":""},
              {"title":"3","artist":"C"},{"title":"4","artist":""}
            ]}
            """);
        Assert.Equal(["1", "2", "3"], result!.Alternates.Select(a => a.Title));
        Assert.Equal(["1", "2", "3 C"], result.FallbackQueries());
    }

    [Fact]
    public void A_missing_search_query_falls_back_to_title_plus_artist()
    {
        Assert.Equal("Blinding Lights The Weeknd", SongQueryParser.Parse("""{"title":"Blinding Lights","artist":"The Weeknd"}""")!.SearchQuery);
        Assert.Equal("Blinding Lights", SongQueryParser.Parse("""{"title":"Blinding Lights"}""")!.SearchQuery);
    }
}

public sealed class RecommendationParserTests
{
    [Fact]
    public void Parses_the_summary_and_songs_with_reasons()
    {
        var result = RecommendationParser.Parse("""
            {"summary":"Dark, distorted phonk built for night drives.",
             "songs":[
               {"title":"Murder In My Mind","artist":"Kordhell","reason":"Heavy cowbell and distorted 808s."},
               {"title":"Close Eyes","artist":"DVRST","reason":"Signature drift-phonk anthem."}
             ]}
            """);

        Assert.Equal("Dark, distorted phonk built for night drives.", result?.Summary);
        Assert.Equal(2, result?.Songs.Count);
        Assert.Equal("Kordhell", result!.Songs[0].Artist);
        Assert.Equal("Signature drift-phonk anthem.", result.Songs[1].Reason);
    }

    [Fact]
    public void Slices_json_out_of_surrounding_prose()
    {
        var result = RecommendationParser.Parse("Here you go!\n{\"songs\":[{\"title\":\"Stronger\",\"artist\":\"Kanye West\"}]}\nEnjoy");
        Assert.Equal("Stronger", Assert.Single(result!.Songs).Title);
        Assert.Equal("", result.Summary);
    }

    [Fact]
    public void Accepts_recommendations_or_tracks_and_why()
    {
        Assert.Equal("Why not", Assert.Single(RecommendationParser.Parse("""{"tracks":[{"title":"T","why":"Why not"}]}""")!.Songs).Reason);
        Assert.Single(RecommendationParser.Parse("""{"recommendations":[{"title":"T"}]}""")!.Songs);
    }

    [Fact]
    public void Drops_blank_titles_and_duplicates()
    {
        var result = RecommendationParser.Parse("""
            {"songs":[{"title":"","artist":"Nobody"},{"title":"Lose Yourself","artist":"Eminem"},{"title":"lose yourself","artist":"eminem"}]}
            """);
        Assert.Single(result!.Songs);
    }

    [Theory]
    [InlineData("""{"songs":[]}""")]
    [InlineData("not json at all")]
    public void No_usable_songs_is_null(string raw) => Assert.Null(RecommendationParser.Parse(raw));

    [Fact]
    public void Caps_the_list_length()
    {
        var songs = string.Join(",", Enumerable.Range(1, 20).Select(i => $"{{\"title\":\"Song {i}\",\"artist\":\"A\"}}"));
        Assert.Equal(RecommendationParser.MaxSongs, RecommendationParser.Parse($"{{\"songs\":[{songs}]}}")!.Songs.Count);
    }

    [Fact]
    public void Salvages_complete_songs_from_an_answer_cut_off_mid_json()
    {
        var result = RecommendationParser.Parse("""
            {"summary": "Late-night \"lo-fi\" beats.", "songs": [
              {"title": "Snowman", "artist": "WYS", "reason": "Soft keys."},
              {"title": "Coffee", "artist": "beabadoobee", "reason": "Warm and hazy."},
              {"title": "Sunset Lov
            """);

        Assert.Equal(["Snowman", "Coffee"], result!.Songs.Select(s => s.Title));
        Assert.Equal("Late-night \"lo-fi\" beats.", result.Summary);
    }

    [Fact]
    public void A_recommendation_searches_for_title_and_artist()
    {
        var q = new SongRecommendation("Stronger", "Kanye West", "").ToSongQuery();
        Assert.Equal("Stronger Kanye West", q.SearchQuery);
        Assert.Equal("stronger|kanye west", new SongRecommendation("Stronger", "Kanye West", "").Key);
    }
}

public sealed class AiModelListsTests
{
    /// <summary>Trimmed from a real <c>GET https://openrouter.ai/api/v1/models</c> answer.</summary>
    private const string OpenRouterModels = """
        {"data":[
          {"id":"openai/gpt-4o","pricing":{"prompt":"0.0000025","completion":"0.00001"},
           "architecture":{"output_modalities":["text"]},"supported_parameters":["tools","response_format"]},
          {"id":"google/gemma-3-27b-it:free","pricing":{"prompt":"0","completion":"0"},
           "architecture":{"output_modalities":["text"]},"supported_parameters":["max_tokens"]},
          {"id":"meta-llama/llama-3.3-70b-instruct:free","pricing":{"prompt":"0","completion":"0"},
           "architecture":{"output_modalities":["text"]},"supported_parameters":["tools","response_format"]},
          {"id":"some/zero-priced","pricing":{"prompt":"0","completion":"0","request":"0"},
           "supported_parameters":["response_format"]},
          {"id":"black-forest-labs/flux-image:free","pricing":{"prompt":"0","completion":"0"},
           "architecture":{"output_modalities":["image"]}},
          {"id":"anthropic/claude-x","pricing":{"prompt":"0.000003","completion":"0.000015"}},
          {"name":"no id"}
        ]}
        """;

    [Fact]
    public void OpenRouter_lists_free_models_first_best_fit_first()
    {
        var models = AiModelLists.ParseOpenRouter(OpenRouterModels);
        Assert.Equal(
            ["meta-llama/llama-3.3-70b-instruct:free", "some/zero-priced", "google/gemma-3-27b-it:free", "anthropic/claude-x", "openai/gpt-4o"],
            models.Select(m => m.Id));
        Assert.Equal(3, models.Count(m => m.Free));
        Assert.DoesNotContain(models, m => m.Id.StartsWith("black-forest-labs", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("<html>")]
    [InlineData("{\"data\":{}}")]
    public void OpenRouter_tolerates_garbage(string body) => Assert.Empty(AiModelLists.ParseOpenRouter(body));

    [Fact]
    public void The_local_server_lists_models_in_server_order_without_embeddings()
    {
        const string ollama = """
            {"object":"list","data":[
              {"id":"qwen2.5:3b","object":"model","created":1735000000,"owned_by":"library"},
              {"id":"nomic-embed-text:latest","object":"model","created":1734000000,"owned_by":"library"},
              {"id":"llama3.2:latest","object":"model","created":1733000000,"owned_by":"library"}
            ]}
            """;
        Assert.Equal(["qwen2.5:3b", "llama3.2:latest"], AiModelLists.ParseLocalServer(ollama));
        Assert.Empty(AiModelLists.ParseLocalServer("{\"object\":\"list\",\"data\":[]}"));
    }

    [Fact]
    public void Mistral_keeps_chat_models_only()
    {
        const string body = """
            {"data":[
              {"id":"mistral-small-latest","capabilities":{"completion_chat":true}},
              {"id":"mistral-embed","capabilities":{"completion_chat":false}},
              {"id":"codestral-latest"},
              {"id":"mistral-ocr-latest","capabilities":{"completion_chat":true}}
            ]}
            """;
        Assert.Equal(["codestral-latest", "mistral-small-latest"], AiModelLists.ParseMistral(body));
    }
}
