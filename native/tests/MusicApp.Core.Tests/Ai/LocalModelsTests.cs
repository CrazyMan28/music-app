using MusicApp.Core.Ai;

namespace MusicApp.Core.Tests.Ai;

// LocalModelsTest.kt, ModelFilesTest.kt and DesktopCatalogTest.kt.
public sealed class LocalModelsTests
{
    [Fact]
    public void ChatML_wraps_system_and_user_turns_and_opens_the_assistant_turn() =>
        Assert.Equal("<|im_start|>system\nsys<|im_end|>\n<|im_start|>user\nhi<|im_end|>\n<|im_start|>assistant\n", ChatFormat.ChatMl.Format("sys", "hi"));

    [Fact]
    public void Gemma_folds_the_system_prompt_into_the_user_turn_and_phi_uses_its_tags()
    {
        Assert.Equal("<start_of_turn>user\nsys\n\nhi<end_of_turn>\n<start_of_turn>model\n", ChatFormat.Gemma.Format("sys", "hi"));
        Assert.Equal("<|system|>sys<|end|><|user|>hi<|end|><|assistant|>", ChatFormat.Phi.Format("sys", "hi"));
    }

    [Fact]
    public void Each_chat_format_names_the_text_that_ends_the_models_turn()
    {
        Assert.Equal(["<|im_end|>", "<|endoftext|>"], ChatFormat.ChatMl.StopStrings());
        Assert.Equal(["<|end|>", "<|endoftext|>"], ChatFormat.Phi.StopStrings());
        Assert.Equal(["<end_of_turn>"], ChatFormat.Gemma.StopStrings());
    }

    [Theory]
    [InlineData("gemma3-1b-it-int4.gguf", ChatFormat.Gemma)]
    [InlineData("microsoft_Phi-4-mini-instruct-Q4_K_M.gguf", ChatFormat.Phi)]
    [InlineData("Qwen2.5-0.5B.gguf", ChatFormat.ChatMl)]
    public void The_format_of_an_imported_file_is_guessed_from_its_name(string name, ChatFormat expected) =>
        Assert.Equal(expected, ChatFormats.GuessFromFileName(name));

    [Fact]
    public void The_computer_catalog_holds_the_old_apps_gguf_files_with_their_checksums()
    {
        var models = LocalModelCatalog.Gguf;
        Assert.Equal(["qwen2.5-0.5b-gguf", "qwen2.5-1.5b-gguf", "phi-4-mini-gguf"], models.Select(m => m.Id));
        Assert.Equal(["qwen2.5-0.5b-instruct-q4_k_m.gguf", "qwen2.5-1.5b-instruct-q4_k_m.gguf", "microsoft_Phi-4-mini-instruct-Q4_K_M.gguf"], models.Select(m => m.FileName));
        Assert.Equal([491_400_032L, 1_117_320_736L, 2_491_874_688L], models.Select(m => m.SizeBytes));
        Assert.All(models, m =>
        {
            Assert.StartsWith("https://huggingface.co/", m.Url, StringComparison.Ordinal);
            Assert.EndsWith("/" + m.FileName, m.Url, StringComparison.Ordinal);
            Assert.Equal(4096, m.MaxTokens);
            Assert.Matches("^[0-9a-f]{64}$", m.Sha256!);
        });
        Assert.Equal("qwen2.5-1.5b-gguf", Assert.Single(models, m => m.Recommended).Id);
        Assert.Equal("74a4da8c9fdbcd15bd1f6d01d621410d31c6fc00986f5eb687824e7b93d7a9db", models[0].Sha256);
        Assert.Equal(ChatFormat.Phi, models[2].Format);
    }

    [Fact]
    public void Bytes_are_shown_the_way_the_catalog_describes_them()
    {
        Assert.Equal("491 MB", ModelFiles.FormatBytes(491_400_032));
        Assert.Equal("1.1 GB", ModelFiles.FormatBytes(1_117_320_736));
        Assert.Equal("2.5 GB", ModelFiles.FormatBytes(2_491_874_688));
        Assert.Equal("12 KB", ModelFiles.FormatBytes(12_345));
        Assert.Equal("7 B", ModelFiles.FormatBytes(7));
    }

    [Fact]
    public void The_size_check_catches_a_truncated_download()
    {
        Assert.Null(ModelFiles.SizeProblem("Qwen", 491_400_032, 491_400_032));
        Assert.Null(ModelFiles.SizeProblem("Custom", 5_000, 0));
        Assert.Equal("The Qwen download is incomplete (1 KB of 491 MB). Try downloading it again.", ModelFiles.SizeProblem("Qwen", 1_200, 491_400_032));
    }

    [Fact]
    public void Phone_model_files_are_refused_on_a_computer_with_a_hint()
    {
        Assert.Null(ModelFiles.FileProblem("qwen.GGUF"));
        Assert.Equal("That's a MediaPipe model for phones. On a computer, pick a GGUF model file (.gguf) - for example from huggingface.co.", ModelFiles.FileProblem("Qwen2.5-0.5B.task"));
        Assert.Equal(ModelFiles.FileProblem("x.task"), ModelFiles.FileProblem("x.litertlm"));
        Assert.Equal("Pick a GGUF (.gguf) model file.", ModelFiles.FileProblem("notes.txt"));
    }

    [Fact]
    public void File_names_from_links_are_made_safe_for_storage()
    {
        Assert.Equal("my_model_.gguf", ModelFiles.SanitizeFileName("my model?.gguf"));
        Assert.Equal("etc_passwd.task", ModelFiles.SanitizeFileName("..etc/passwd.task"));
        Assert.Equal("model", ModelFiles.SanitizeFileName("..."));
        Assert.Equal(120, ModelFiles.SanitizeFileName(new string('a', 300)).Length);
    }
}
