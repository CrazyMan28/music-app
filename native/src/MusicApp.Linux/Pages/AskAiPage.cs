using MusicApp.Core.Ai;
using MusicApp.Linux.Ui;

namespace MusicApp.Linux.Pages;

/// <summary>
/// Ask AI: "Name that song" (a description to the likely song and videos for it), Discover (a mood or reference
/// to suggested songs, each looked up), and Library chat. When the AI isn't set up, each view says what's missing
/// and opens AI settings. All AI calls run off the main loop.
/// </summary>
public sealed class AskAiPage
{
    private readonly UiContext _ui;
    private readonly Adw.ToolbarView _view = Adw.ToolbarView.New();
    private readonly Adw.ViewStack _stack = Adw.ViewStack.New();
    private readonly Gtk.Stack _nameStack = Gtk.Stack.New();
    private readonly Gtk.Stack _discoverStack = Gtk.Stack.New();
    private readonly Adw.StatusPage _nameProblem = Adw.StatusPage.New();
    private readonly Adw.StatusPage _discoverProblem = Adw.StatusPage.New();
    private readonly LibraryChatView _chat;

    public AskAiPage(UiContext ui)
    {
        _ui = ui;
        var header = Adw.HeaderBar.New();
        var switcher = Adw.ViewSwitcher.New();
        switcher.SetStack(_stack);
        switcher.SetPolicy(Adw.ViewSwitcherPolicy.Wide);
        header.SetTitleWidget(switcher);
        _view.AddTopBar(header);

        _stack.AddTitledWithIcon(NameThatSong(), "name", "Name that song", "edit-find-symbolic");
        _stack.AddTitledWithIcon(Discover(), "discover", "Discover", "starred-symbolic");
        _chat = new LibraryChatView(ui);
        _stack.AddTitledWithIcon(_chat.Widget, "chat", "Library chat", "chat-message-new-symbolic");
        _view.SetContent(_stack);

        ui.Core.Ai.ReadinessChanged += (_, _) => UiThread.Post(ShowReadiness);
        ShowReadiness();
    }

    public Gtk.Widget Widget => _view;

    private void ShowReadiness()
    {
        var problem = AiUiModel.Problem(_ui.Core.Ai.Readiness());
        Show(_nameStack, _nameProblem, problem);
        Show(_discoverStack, _discoverProblem, problem);
        _chat.ShowReadiness(AiUiModel.ChatProblem(_ui.Core.Ai.ChatReadiness()));
    }

    private static void Show(Gtk.Stack stack, Adw.StatusPage page, AiProblem? problem)
    {
        if (problem is null)
        {
            if (stack.GetVisibleChildName() == "problem") stack.SetVisibleChildName("ask");
            return;
        }
        page.SetTitle(problem.Title);
        page.SetDescription(problem.Description);
        stack.SetVisibleChildName("problem");
    }

    /// <summary>A status page with the button to AI settings.</summary>
    internal static Adw.StatusPage ProblemPage(UiContext ui, Adw.StatusPage page)
    {
        page.SetIconName("dialog-information-symbolic");
        var open = Gtk.Button.NewWithLabel("Open AI settings");
        open.AddCssClass("pill");
        open.AddCssClass("suggested-action");
        open.SetHalign(Gtk.Align.Center);
        open.OnClicked += (_, _) => ui.Navigate("ai-settings");
        page.SetChild(open);
        return page;
    }

    private Gtk.Widget NameThatSong()
    {
        var entry = Gtk.Entry.New();
        entry.SetPlaceholderText("“the song from the car ad that goes la la la”");
        entry.SetHexpand(true);
        Accessibility.SetLabel(entry, "Describe the song");
        var ask = Gtk.Button.NewWithLabel("Find it");
        ask.AddCssClass("suggested-action");
        var line = Gtk.Box.New(Gtk.Orientation.Horizontal, 6);
        line.Append(entry);
        line.Append(ask);

        var guess = Gtk.Label.New(null);
        guess.SetWrap(true);
        guess.SetXalign(0);
        guess.AddCssClass("title-4");
        guess.SetSelectable(true);
        var alternates = Gtk.Label.New(null);
        alternates.SetWrap(true);
        alternates.SetXalign(0);
        alternates.AddCssClass("dim-label");
        var spinner = Gtk.Spinner.New();
        spinner.SetVisible(false);
        var candidates = new CandidateList(_ui);

        var body = Column(line, Hint("Describe a song any way you remember it: lyrics, a melody, where you heard it."), spinner, guess, alternates, candidates.Widget);
        CancellationTokenSource? running = null;
        void Run()
        {
            var text = entry.GetText().Trim();
            if (text.Length == 0) return;
            running?.Cancel();
            var cts = running = new CancellationTokenSource();
            spinner.SetSpinning(true);
            spinner.SetVisible(true);
            ask.SetSensitive(false);
            guess.SetText("");
            alternates.SetText("");
            candidates.Clear();
            UiThread.Run(async () =>
            {
                try
                {
                    var result = await Task.Run(() => _ui.Core.Ai.NameThatSongAsync(text, cts.Token), cts.Token);
                    if (cts.IsCancellationRequested) return;
                    if (!result.IsSuccess)
                    {
                        guess.SetText(result.Error!);
                        return;
                    }
                    var answer = result.Value!;
                    guess.SetText(answer.Query.Artist.Length > 0 ? $"{answer.Query.Title} – {answer.Query.Artist}" : answer.Query.Title);
                    alternates.SetVisible(answer.Query.Alternates.Count > 0);
                    if (answer.Query.Alternates.Count > 0)
                        alternates.SetText("Or maybe: " + string.Join(" · ", answer.Query.Alternates.Select(a => $"{a.Title} – {a.Artist}")));
                    await candidates.LoadLibraryAsync(cts.Token);
                    if (answer.Candidates.Count == 0) candidates.AddMissing("No videos found", "Try describing it another way.");
                    foreach (var c in answer.Candidates) candidates.Add(c);
                }
                catch (OperationCanceledException) when (cts.IsCancellationRequested)
                {
                }
                finally
                {
                    if (running == cts)
                    {
                        spinner.SetSpinning(false);
                        spinner.SetVisible(false);
                        ask.SetSensitive(true);
                    }
                }
            }, e => guess.SetText($"Something went wrong: {e.Message}"));
        }
        entry.OnActivate += (_, _) => Run();
        ask.OnClicked += (_, _) => Run();

        _nameStack.AddNamed(body, "ask");
        _nameStack.AddNamed(ProblemPage(_ui, _nameProblem), "problem");
        return _nameStack;
    }

    private Gtk.Widget Discover()
    {
        var entry = Gtk.Entry.New();
        entry.SetPlaceholderText("“rainy evening jazz” or “songs like Daft Punk”");
        entry.SetHexpand(true);
        Accessibility.SetLabel(entry, "What do you feel like");
        var ask = Gtk.Button.NewWithLabel("Suggest");
        ask.AddCssClass("suggested-action");
        var line = Gtk.Box.New(Gtk.Orientation.Horizontal, 6);
        line.Append(entry);
        line.Append(ask);

        var summary = Gtk.Label.New(null);
        summary.SetWrap(true);
        summary.SetXalign(0);
        summary.SetSelectable(true);
        var spinner = Gtk.Spinner.New();
        spinner.SetVisible(false);
        var candidates = new CandidateList(_ui);
        var body = Column(line, Hint("A mood, an activity or artists you like. Each suggestion is looked up so you can play it."), spinner, summary, candidates.Widget);

        CancellationTokenSource? running = null;
        void Run()
        {
            var text = entry.GetText().Trim();
            if (text.Length == 0) return;
            running?.Cancel();
            var cts = running = new CancellationTokenSource();
            spinner.SetSpinning(true);
            spinner.SetVisible(true);
            ask.SetSensitive(false);
            summary.SetText("");
            candidates.Clear();
            UiThread.Run(async () =>
            {
                try
                {
                    var result = await Task.Run(() => _ui.Core.Ai.RecommendSongsAsync(text, cts.Token), cts.Token);
                    if (cts.IsCancellationRequested) return;
                    if (!result.IsSuccess)
                    {
                        summary.SetText(result.Error!);
                        return;
                    }
                    var answer = result.Value!;
                    summary.SetText(answer.Summary.Length > 0 ? answer.Summary : $"{answer.Songs.Count} suggestions");
                    summary.SetText($"{summary.GetText()}\nLooking them up…");
                    var matches = await Task.Run(() => _ui.Core.Ai.FindMatchesAsync(answer.Songs, cts.Token), cts.Token);
                    await candidates.LoadLibraryAsync(cts.Token);
                    if (cts.IsCancellationRequested) return;
                    summary.SetText(answer.Summary);
                    foreach (var song in answer.Songs)
                    {
                        var title = song.Artist.Length > 0 ? $"{song.Title} – {song.Artist}" : song.Title;
                        if (matches.TryGetValue(song.Key, out var match) && match is not null) candidates.Add(match, song.Reason, title);
                        else candidates.AddMissing(title, song.Reason);
                    }
                }
                catch (OperationCanceledException) when (cts.IsCancellationRequested)
                {
                }
                finally
                {
                    if (running == cts)
                    {
                        spinner.SetSpinning(false);
                        spinner.SetVisible(false);
                        ask.SetSensitive(true);
                    }
                }
            }, e => summary.SetText($"Something went wrong: {e.Message}"));
        }
        entry.OnActivate += (_, _) => Run();
        ask.OnClicked += (_, _) => Run();

        _discoverStack.AddNamed(body, "ask");
        _discoverStack.AddNamed(ProblemPage(_ui, _discoverProblem), "problem");
        return _discoverStack;
    }

    private static Gtk.Label Hint(string text)
    {
        var hint = Gtk.Label.New(text);
        hint.SetWrap(true);
        hint.SetXalign(0);
        hint.AddCssClass("dim-label");
        hint.AddCssClass("caption");
        return hint;
    }

    private static Gtk.Widget Column(params Gtk.Widget[] children)
    {
        var box = Gtk.Box.New(Gtk.Orientation.Vertical, 12);
        foreach (var c in children) box.Append(c);
        var clamp = Adw.Clamp.New();
        clamp.SetMaximumSize(760);
        clamp.SetChild(box);
        clamp.SetMarginTop(18);
        clamp.SetMarginBottom(24);
        clamp.SetMarginStart(12);
        clamp.SetMarginEnd(12);
        var scroll = Gtk.ScrolledWindow.New();
        scroll.SetPolicy(Gtk.PolicyType.Never, Gtk.PolicyType.Automatic);
        scroll.SetChild(clamp);
        scroll.SetVexpand(true);
        return scroll;
    }
}
