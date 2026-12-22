using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MusicApp.Core.Ai;

namespace MusicApp.Presentation.Ai;

/// <summary>
/// Library chat (AiChatViewModel.kt): saved conversations, the visible turns of the selected one, sending, and the
/// Confirm step the assistant asks for before deleting anything. A new chat is only created with its first message.
/// The store raises <see cref="IChatStore.Changed"/> on any thread; the list is reloaded through the dispatcher.
/// </summary>
public sealed partial class LibraryChatViewModel : ObservableObject
{
    /// <summary>Prefix for the readiness problem: chat needs tool calling, which only the cloud or a local server does.</summary>
    public const string CloudOnlyNote = "Library chat needs a cloud AI or a local server: it uses tools that on-device models can't.";

    private readonly IAiAssistant _ai;
    private readonly IChatStore _chats;
    private readonly LibraryChatAssistant _assistant;
    private readonly IUiDispatcher _ui;
    private CancellationTokenSource? _sendCts;
    private int _reloadQueued;

    public LibraryChatViewModel(IAiAssistant ai, IChatStore chats, LibraryChatAssistant assistant, IUiDispatcher ui)
    {
        _ai = ai;
        _chats = chats;
        _assistant = assistant;
        _ui = ui;
        _ai.ReadinessChanged += (_, _) => _ui.Post(RefreshStatus);
        _chats.Changed += (_, _) =>
        {
            // Sending writes several rows; one reload for the burst is enough.
            if (Interlocked.Exchange(ref _reloadQueued, 1) == 0) _ui.Post(() => _ = ReloadSessionsAsync());
        };
        Messages.CollectionChanged += (_, _) => IsEmpty = Messages.Count == 0;
        RefreshStatus();
    }

    /// <summary>"Open AI settings" on the setup notice.</summary>
    public event EventHandler? AiSettingsRequested;

    public ObservableCollection<ChatSessionItem> Sessions { get; } = [];

    public ObservableCollection<VisibleChatMessage> Messages { get; } = [];

    /// <summary>No turns to show: the screen shows <see cref="Hint"/>.</summary>
    [ObservableProperty]
    public partial bool IsEmpty { get; private set; } = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelection))]
    public partial ChatSessionItem? SelectedSession { get; private set; }

    public bool HasSelection => SelectedSession is not null;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SendCommand))]
    public partial string Draft { get; set; } = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SendCommand))]
    public partial bool IsSending { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    public partial string? Error { get; private set; }

    public bool HasError => Error is not null;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SendCommand))]
    public partial bool HasProblem { get; private set; }

    [ObservableProperty]
    public partial string StatusText { get; private set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPending), nameof(PendingText))]
    [NotifyCanExecuteChangedFor(nameof(ConfirmPendingCommand), nameof(DismissPendingCommand))]
    public partial PendingLibraryConfirm? Pending { get; private set; }

    public bool HasPending => Pending is not null;

    public string PendingText => Pending switch
    {
        { Action: PendingLibraryAction.DeletePlaylist } p => $"Delete the playlist “{p.Label}”? This can't be undone.",
        { } p => $"Delete “{p.Label}” from this PC? This can't be undone.",
        _ => "",
    };

    /// <summary>Shown when the conversation is empty.</summary>
    public static string Hint => "Ask about your library: “Which songs have I liked?”, “Make a playlist of my 80s songs”, “Delete the duplicates of Dancing Queen”.";

    [RelayCommand]
    private void OpenAiSettings() => AiSettingsRequested?.Invoke(this, EventArgs.Empty);

    private void RefreshStatus()
    {
        var status = AiStatus.Describe(_ai.ChatReadiness());
        HasProblem = status.HasProblem;
        StatusText = status.HasProblem ? $"{CloudOnlyNote} {status.Text}" : status.Text;
    }

    public Task LoadAsync() => ReloadSessionsAsync();

    private async Task ReloadSessionsAsync()
    {
        Interlocked.Exchange(ref _reloadQueued, 0);
        try
        {
            var sessions = await Task.Run(() => _chats.GetSessionsAsync()).ConfigureAwait(false);
            await _ui.InvokeAsync(() =>
            {
                var selectedId = SelectedSession?.Id;
                Sessions.Clear();
                foreach (var s in sessions) Sessions.Add(new ChatSessionItem(s));
                SelectedSession = selectedId is { } id ? Sessions.FirstOrDefault(s => s.Id == id) : null;
                if (selectedId is not null && SelectedSession is null && !IsSending) Messages.Clear();
            }).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            await _ui.InvokeAsync(() => Error = $"Couldn't load your chats: {ex.Message}").ConfigureAwait(false);
        }
    }

    /// <summary>Opens a saved conversation.</summary>
    public async Task SelectAsync(ChatSessionItem? session)
    {
        if (IsSending) return;
        SelectedSession = session;
        Pending = null;
        Error = null;
        if (session is null)
        {
            Messages.Clear();
            return;
        }
        await LoadMessagesAsync(session.Id).ConfigureAwait(false);
    }

    [RelayCommand]
    private void NewChat()
    {
        if (IsSending) return;
        SelectedSession = null;
        Pending = null;
        Error = null;
        Messages.Clear();
    }

    private bool CanSend() => !IsSending && !HasProblem && Draft.Trim().Length > 0;

    [RelayCommand(CanExecute = nameof(CanSend))]
    public async Task SendAsync()
    {
        var text = Draft.Trim();
        if (text.Length == 0 || IsSending) return;
        IsSending = true;
        Error = null;
        Pending = null;
        Draft = "";
        Messages.Add(new VisibleChatMessage(0, VisibleChatKind.User, text, false));
        var cts = _sendCts = new CancellationTokenSource();
        var sessionId = SelectedSession?.Id;
        try
        {
            var (id, result) = await Task.Run(async () =>
            {
                var sid = sessionId ?? await _chats.CreateSessionAsync(ct: cts.Token).ConfigureAwait(false);
                return (sid, await _assistant.SendUserMessageAsync(sid, text, cts.Token).ConfigureAwait(false));
            }).ConfigureAwait(false);

            var sessions = await Task.Run(() => _chats.GetSessionsAsync()).ConfigureAwait(false);
            var stored = await Task.Run(() => _chats.GetMessagesAsync(id)).ConfigureAwait(false);
            await _ui.InvokeAsync(() =>
            {
                Sessions.Clear();
                foreach (var s in sessions) Sessions.Add(new ChatSessionItem(s));
                SelectedSession = Sessions.FirstOrDefault(s => s.Id == id);
                ShowMessages(stored);
                if (!result.IsSuccess)
                {
                    Error = result.Error;
                    if (Draft.Length == 0) Draft = text;
                }
                else
                {
                    Pending = result.Value!.PendingConfirm;
                }
            }).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            await _ui.InvokeAsync(() =>
            {
                if (Messages.Count > 0 && Messages[^1].Id == 0) Messages.RemoveAt(Messages.Count - 1);
                if (Draft.Length == 0) Draft = text;
            }).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            await _ui.InvokeAsync(() =>
            {
                if (Messages.Count > 0 && Messages[^1].Id == 0) Messages.RemoveAt(Messages.Count - 1);
                Error = $"Something went wrong: {AiErrorText.For(ex)}";
                if (Draft.Length == 0) Draft = text;
            }).ConfigureAwait(false);
        }
        finally
        {
            await _ui.InvokeAsync(() => IsSending = false).ConfigureAwait(false);
        }
    }

    /// <summary>Stops waiting for the answer; the unfinished turn is dropped and the text given back.</summary>
    [RelayCommand]
    private void StopSending() => _sendCts?.Cancel();

    private bool CanAnswerPending() => Pending is not null;

    /// <summary>The only path that deletes: the user pressed Confirm.</summary>
    [RelayCommand(CanExecute = nameof(CanAnswerPending))]
    public async Task ConfirmPendingAsync()
    {
        if (Pending is not { } pending || SelectedSession is not { } session) return;
        Pending = null;
        try
        {
            var result = await Task.Run(() => _assistant.ConfirmPendingAsync(session.Id, pending)).ConfigureAwait(false);
            await _ui.InvokeAsync(() => Error = result.IsSuccess ? null : result.Error).ConfigureAwait(false);
            await LoadMessagesAsync(session.Id).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            await _ui.InvokeAsync(() => Error = $"Couldn't delete: {ex.Message}").ConfigureAwait(false);
        }
    }

    [RelayCommand(CanExecute = nameof(CanAnswerPending))]
    private void DismissPending() => Pending = null;

    public async Task RenameAsync(ChatSessionItem session, string title)
    {
        try
        {
            await Task.Run(() => _chats.RenameSessionAsync(session.Id, title)).ConfigureAwait(false);
            await ReloadSessionsAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            await _ui.InvokeAsync(() => Error = $"Couldn't rename the chat: {ex.Message}").ConfigureAwait(false);
        }
    }

    public async Task DeleteAsync(ChatSessionItem session)
    {
        try
        {
            await Task.Run(() => _chats.DeleteSessionAsync(session.Id)).ConfigureAwait(false);
            await _ui.InvokeAsync(() =>
            {
                if (SelectedSession?.Id == session.Id)
                {
                    SelectedSession = null;
                    Pending = null;
                    Messages.Clear();
                }
            }).ConfigureAwait(false);
            await ReloadSessionsAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            await _ui.InvokeAsync(() => Error = $"Couldn't delete the chat: {ex.Message}").ConfigureAwait(false);
        }
    }

    private async Task LoadMessagesAsync(long sessionId)
    {
        try
        {
            var stored = await Task.Run(() => _chats.GetMessagesAsync(sessionId)).ConfigureAwait(false);
            await _ui.InvokeAsync(() =>
            {
                if (SelectedSession?.Id == sessionId) ShowMessages(stored);
            }).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            await _ui.InvokeAsync(() => Error = $"Couldn't load the chat: {ex.Message}").ConfigureAwait(false);
        }
    }

    private void ShowMessages(IReadOnlyList<StoredChatMessage> stored)
    {
        Messages.Clear();
        foreach (var m in LibraryChatAssistant.Visible(stored)) Messages.Add(m);
    }
}

/// <summary>A saved conversation in the list.</summary>
public sealed class ChatSessionItem(ChatSession session)
{
    public ChatSession Session { get; } = session;
    public long Id => Session.Id;
    public string Title => Session.Title;
    public string UpdatedText => Session.UpdatedAt.ToLocalTime().ToString("g", System.Globalization.CultureInfo.CurrentCulture);
}
