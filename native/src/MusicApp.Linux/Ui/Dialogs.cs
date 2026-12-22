namespace MusicApp.Linux.Ui;

/// <summary>Small libadwaita dialogs.</summary>
public static class Dialogs
{
    /// <summary>Asks for a line of text (a playlist name). Null when cancelled or empty.</summary>
    public static Task<string?> AskTextAsync(Gtk.Widget parent, string heading, string initial, string okLabel)
    {
        var done = new TaskCompletionSource<string?>();
        var dialog = Adw.AlertDialog.New(heading, null);
        var entry = Gtk.Entry.New();
        entry.SetText(initial);
        entry.SetActivatesDefault(true);
        dialog.SetExtraChild(entry);
        dialog.AddResponse("cancel", "Cancel");
        dialog.AddResponse("ok", okLabel);
        dialog.SetResponseAppearance("ok", Adw.ResponseAppearance.Suggested);
        dialog.SetDefaultResponse("ok");
        dialog.SetCloseResponse("cancel");
        dialog.OnResponse += (_, args) =>
        {
            var text = entry.GetText().Trim();
            done.TrySetResult(args.Response == "ok" && text.Length > 0 ? text : null);
        };
        dialog.Present(parent);
        entry.GrabFocus();
        return done.Task;
    }

    /// <summary>Asks to confirm something that cannot be undone. True when confirmed.</summary>
    public static Task<bool> ConfirmAsync(Gtk.Widget parent, string heading, string body, string destructiveLabel)
    {
        var done = new TaskCompletionSource<bool>();
        var dialog = Adw.AlertDialog.New(heading, body);
        dialog.AddResponse("cancel", "Cancel");
        dialog.AddResponse("confirm", destructiveLabel);
        dialog.SetResponseAppearance("confirm", Adw.ResponseAppearance.Destructive);
        dialog.SetDefaultResponse("cancel");
        dialog.SetCloseResponse("cancel");
        dialog.OnResponse += (_, args) => done.TrySetResult(args.Response == "confirm");
        dialog.Present(parent);
        return done.Task;
    }

    /// <summary>Opens a folder in the file manager; with a file, the folder that holds it with the file selected.</summary>
    public static async Task OpenFolderAsync(Gtk.Window parent, string path)
    {
        var launcher = Gtk.FileLauncher.New(Gio.FileHelper.NewForPath(path));
        if (File.Exists(path)) await launcher.OpenContainingFolderAsync(parent);
        else await launcher.LaunchAsync(parent);
    }
}
