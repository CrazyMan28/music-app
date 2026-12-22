using MusicApp.Core.Ai;
using MusicApp.Linux.Ui;

namespace MusicApp.Linux.Pages;

/// <summary>
/// Library chat: saved conversations on the left, the selected one on the right. The assistant can search, play,
/// make playlists and label songs; deleting a song or playlist always asks first (Adw.AlertDialog).
/// </summary>
public sealed class LibraryChatView
{
    private readonly UiContext _ui;
    private readonly Gtk.Stack _root = Gtk.Stack.New();
    private readonly Adw.StatusPage _problem = Adw.StatusPage.New();
    private readonly Gtk.ListBox _sessions = Gtk.ListBox.New();
    private readonly Gtk.ListBox _messages = Gtk.ListBox.New();
    private readonly Gtk.ScrolledWindow _messagesScroll = Gtk.ScrolledWindow.New();
    private readonly Gtk.Stack _conversation = Gtk.Stack.New();
    private readonly Gtk.Label _title = Gtk.Label.New(null);
    private readonly Gtk.Entry _input = Gtk.Entry.New();
    private readonly Gtk.Button _send = Gtk.Button.NewFromIconName("mail-send-symbolic");
    private readonly Gtk.Spinner _thinking = Gtk.Spinner.New();
    private readonly Gtk.Label _error = Gtk.Label.New(null);
    private IReadOnlyList<ChatSession> _sessionList = [];
    private long? _current;
    private bool _sending;
    private bool _reloadQueued;

    public LibraryChatView(UiContext ui)
    {
        _ui = ui;
        _sessions.AddCssClass("navigation-sidebar");
        _sessions.SetSelectionMode(Gtk.SelectionMode.Single);
        _sessions.OnRowSelected += (_, args) =>
        {
            if (args.Row is { } row && row.GetIndex() < _sessionList.Count) Open(_sessionList[row.GetIndex()].Id);
        };
        var newChat = Gtk.Button.NewWithLabel("New chat");
        newChat.SetMarginStart(6);
        newChat.SetMarginEnd(6);
        newChat.SetMarginTop(6);
        newChat.OnClicked += (_, _) => NewChat();
        var sessionsScroll = Gtk.ScrolledWindow.New();
        sessionsScroll.SetPolicy(Gtk.PolicyType.Never, Gtk.PolicyType.Automatic);
        sessionsScroll.SetChild(_sessions);
        sessionsScroll.SetVexpand(true);
        var left = Gtk.Box.New(Gtk.Orientation.Vertical, 6);
        left.Append(newChat);
        left.Append(sessionsScroll);
        left.SetSizeRequest(200, -1);

        _title.SetXalign(0);
        _title.SetHexpand(true);
        _title.SetEllipsize(Pango.EllipsizeMode.End);
        _title.AddCssClass("heading");
        var menu = Gtk.MenuButton.New();
        menu.SetIconName("view-more-symbolic");
        menu.AddCssClass("flat");
        menu.SetTooltipText("Chat options");
        Accessibility.SetLabel(menu, "Chat options");
        var actions = Gio.SimpleActionGroup.New();
        var renameAction = Gio.SimpleAction.New("rename", null);
        renameAction.OnActivate += (_, _) => RenameCurrent();
        actions.AddAction(renameAction);
        var deleteAction = Gio.SimpleAction.New("delete", null);
        deleteAction.OnActivate += (_, _) => DeleteCurrent();
        actions.AddAction(deleteAction);
        _root.InsertActionGroup("chat", actions);
        var model = Gio.Menu.New();
        model.Append("Rename…", "chat.rename");
        model.Append("Delete chat", "chat.delete");
        menu.SetMenuModel(model);
        var top = Gtk.Box.New(Gtk.Orientation.Horizontal, 6);
        top.SetMarginStart(12);
        top.SetMarginEnd(6);
        top.SetMarginTop(6);
        top.Append(_title);
        top.Append(menu);

        _messages.SetSelectionMode(Gtk.SelectionMode.None);
        _messages.AddCssClass("chat-messages");
        var clamp = Adw.Clamp.New();
        clamp.SetMaximumSize(760);
        clamp.SetChild(_messages);
        clamp.SetMarginStart(12);
        clamp.SetMarginEnd(12);
        clamp.SetMarginTop(6);
        clamp.SetMarginBottom(6);
        _messagesScroll.SetPolicy(Gtk.PolicyType.Never, Gtk.PolicyType.Automatic);
        _messagesScroll.SetChild(clamp);
        _messagesScroll.SetVexpand(true);

        var empty = Adw.StatusPage.New();
        empty.SetIconName("chat-message-new-symbolic");
        empty.SetTitle("Ask about your library");
        empty.SetDescription("“Make a playlist of my calm songs”, “what did I add last week?”, “play something by Aurora Fields”.");
        _conversation.AddNamed(_messagesScroll, "messages");
        _conversation.AddNamed(empty, "empty");

        _input.SetPlaceholderText("Message");
        _input.SetHexpand(true);
        _input.SetMaxLength(AiUiModel.ChatMaxInput);
        Accessibility.SetLabel(_input, "Message to the library assistant");
        _input.OnActivate += (_, _) => Send();
        _send.AddCssClass("suggested-action");
        _send.SetTooltipText("Send");
        Accessibility.SetLabel(_send, "Send");
        _send.OnClicked += (_, _) => Send();
        var inputLine = Gtk.Box.New(Gtk.Orientation.Horizontal, 6);
        inputLine.Append(_thinking);
        inputLine.Append(_input);
        inputLine.Append(_send);
        _thinking.SetVisible(false);
        _error.AddCssClass("error");
        _error.SetWrap(true);
        _error.SetXalign(0);
        _error.SetVisible(false);
        var bottom = Gtk.Box.New(Gtk.Orientation.Vertical, 4);
        bottom.Append(_error);
        bottom.Append(inputLine);
        var bottomClamp = Adw.Clamp.New();
        bottomClamp.SetMaximumSize(760);
        bottomClamp.SetChild(bottom);
        bottomClamp.SetMarginStart(12);
        bottomClamp.SetMarginEnd(12);
        bottomClamp.SetMarginBottom(12);

        var right = Gtk.Box.New(Gtk.Orientation.Vertical, 0);
        right.SetHexpand(true);
        right.Append(top);
        right.Append(_conversation);
        right.Append(bottomClamp);

        var paned = Gtk.Paned.New(Gtk.Orientation.Horizontal);
        paned.SetStartChild(left);
        paned.SetEndChild(right);
        paned.SetResizeStartChild(false);
        paned.SetShrinkStartChild(false);
        paned.SetPosition(220);

        _root.AddNamed(paned, "chat");
        _root.AddNamed(AskAiPage.ProblemPage(ui, _problem), "problem");

        ui.Core.Chats.Changed += (_, _) => UiThread.Post(QueueReload);
        QueueReload();
    }

    public Gtk.Widget Widget => _root;

    public void ShowReadiness(AiProblem? problem)
    {
        if (problem is null)
        {
            _root.SetVisibleChildName("chat");
            return;
        }
        _problem.SetTitle(problem.Title);
        _problem.SetDescription(problem.Description);
        _root.SetVisibleChildName("problem");
    }

    /// <summary>Several store changes in a row (a turn writes a few messages) reload once.</summary>
    private void QueueReload()
    {
        if (_reloadQueued) return;
        _reloadQueued = true;
        UiThread.Post(() =>
        {
            _reloadQueued = false;
            _ui.Run(ReloadAsync, "Could not read the chats");
        });
    }

    private async Task ReloadAsync()
    {
        var sessions = await Task.Run(() => _ui.Core.Chats.GetSessionsAsync());
        _sessionList = sessions;
        _sessions.RemoveAll();
        foreach (var s in sessions)
        {
            var label = Gtk.Label.New(s.Title);
            label.SetXalign(0);
            label.SetEllipsize(Pango.EllipsizeMode.End);
            label.SetMarginTop(6);
            label.SetMarginBottom(6);
            _sessions.Append(label);
        }
        if (_current is { } id && sessions.Any(s => s.Id == id))
        {
            var index = sessions.ToList().FindIndex(s => s.Id == id);
            _sessions.SelectRow(_sessions.GetRowAtIndex(index));
            await ShowMessagesAsync(id);
        }
        else if (sessions.Count > 0) _sessions.SelectRow(_sessions.GetRowAtIndex(0));
        else
        {
            _current = null;
            _title.SetText("New chat");
            _messages.RemoveAll();
            _conversation.SetVisibleChildName("empty");
        }
    }

    private void Open(long id)
    {
        if (_current == id && _messages.GetFirstChild() is not null) return;
        _current = id;
        _error.SetVisible(false);
        _ui.Run(() => ShowMessagesAsync(id), "Could not read the chat");
    }

    private async Task ShowMessagesAsync(long id)
    {
        var stored = await Task.Run(() => _ui.Core.Chats.GetMessagesAsync(id));
        if (_current != id) return;
        _title.SetText(_sessionList.FirstOrDefault(s => s.Id == id)?.Title ?? "Chat");
        _messages.RemoveAll();
        var visible = LibraryChatAssistant.Visible(stored);
        foreach (var m in visible) _messages.Append(Bubble(m));
        _conversation.SetVisibleChildName(visible.Count == 0 ? "empty" : "messages");
        ScrollToEnd();
    }

    private static Gtk.Widget Bubble(VisibleChatMessage m)
    {
        var label = Gtk.Label.New(m.Text);
        label.SetWrap(true);
        label.SetWrapMode(Pango.WrapMode.WordChar);
        label.SetXalign(0);
        label.SetSelectable(m.Kind != VisibleChatKind.ToolActivity);
        label.SetMaxWidthChars(60);
        var box = Gtk.Box.New(Gtk.Orientation.Horizontal, 0);
        box.SetMarginTop(4);
        box.SetMarginBottom(4);
        switch (m.Kind)
        {
            case VisibleChatKind.User:
                label.AddCssClass("chat-user");
                box.SetHalign(Gtk.Align.End);
                break;
            case VisibleChatKind.Assistant:
                label.AddCssClass("chat-assistant");
                box.SetHalign(Gtk.Align.Start);
                break;
            default:
                label.AddCssClass("dim-label");
                label.AddCssClass("caption");
                box.SetHalign(Gtk.Align.Start);
                break;
        }
        box.Append(label);
        return box;
    }

    private void ScrollToEnd() =>
        UiThread.Post(() =>
        {
            var adj = _messagesScroll.GetVadjustment();
            adj.SetValue(adj.GetUpper());
        });

    private void NewChat() =>
        _ui.Run(async () =>
        {
            var id = await Task.Run(() => _ui.Core.Chats.CreateSessionAsync());
            _current = id;
            _input.GrabFocus();
        }, "Could not start a chat");

    private void Send()
    {
        var text = _input.GetText().Trim();
        if (text.Length == 0 || _sending) return;
        _sending = true;
        _input.SetSensitive(false);
        _send.SetSensitive(false);
        _thinking.SetVisible(true);
        _thinking.SetSpinning(true);
        _error.SetVisible(false);
        _messages.Append(Bubble(new VisibleChatMessage(0, VisibleChatKind.User, text, false)));
        _conversation.SetVisibleChildName("messages");
        ScrollToEnd();
        UiThread.Run(async () =>
        {
            long id;
            PendingLibraryConfirm? pending;
            try
            {
                id = _current ?? await Task.Run(() => _ui.Core.Chats.CreateSessionAsync());
                _current = id;
                var result = await Task.Run(() => _ui.Core.ChatAssistant.SendUserMessageAsync(id, text));
                if (!result.IsSuccess)
                {
                    ShowError(result.Error!);
                    await ShowMessagesAsync(id);
                    return;
                }
                _input.SetText("");
                await ShowMessagesAsync(id);
                pending = result.Value!.PendingConfirm;
            }
            finally
            {
                _sending = false;
                _input.SetSensitive(true);
                _send.SetSensitive(true);
                _thinking.SetSpinning(false);
                _thinking.SetVisible(false);
                _input.GrabFocus();
            }
            // Deleting a song or playlist only ever happens here, after the user says so.
            if (pending is not null) await ConfirmAsync(id, pending);
        }, e => ShowError($"Something went wrong: {e.Message}"));
    }

    private async Task ConfirmAsync(long sessionId, PendingLibraryConfirm pending)
    {
        var text = AiUiModel.ConfirmText(pending);
        if (!await Dialogs.ConfirmAsync(_ui.Window, text.Heading, text.Body, text.Button)) return;
        var result = await Task.Run(() => _ui.Core.ChatAssistant.ConfirmPendingAsync(sessionId, pending));
        if (!result.IsSuccess) ShowError(result.Error!);
        else _ui.Toast(result.Value!);
        await ShowMessagesAsync(sessionId);
    }

    private void ShowError(string message)
    {
        _error.SetText(message);
        _error.SetVisible(true);
    }

    private void RenameCurrent()
    {
        if (_current is not { } id) return;
        var title = _sessionList.FirstOrDefault(s => s.Id == id)?.Title ?? "";
        _ui.Run(async () =>
        {
            var name = await Dialogs.AskTextAsync(_ui.Window, "Rename chat", title, "Rename");
            if (name is not null) await Task.Run(() => _ui.Core.Chats.RenameSessionAsync(id, name));
        }, "Could not rename the chat");
    }

    private void DeleteCurrent()
    {
        if (_current is not { } id) return;
        var title = _sessionList.FirstOrDefault(s => s.Id == id)?.Title ?? "this chat";
        _ui.Run(async () =>
        {
            if (!await Dialogs.ConfirmAsync(_ui.Window, $"Delete “{title}”?", "The conversation is removed. Your songs and playlists stay.", "Delete")) return;
            _current = null;
            await Task.Run(() => _ui.Core.Chats.DeleteSessionAsync(id));
        }, "Could not delete the chat");
    }
}
