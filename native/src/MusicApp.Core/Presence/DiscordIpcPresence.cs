namespace MusicApp.Core.Presence;

public sealed class DiscordIpcPresence : IDiscordPresence
{
    public const string LogoAsset = "musicapp_logo";

    public DiscordIpcPresence(string applicationId) : this(applicationId, SystemDiscordIpcConnector.ForThisMachine(), Environment.ProcessId, TimeSpan.FromSeconds(15), TimeSpan.FromSeconds(5)) { }

    public DiscordIpcPresence(string applicationId, IDiscordIpcConnector connector, int processId, TimeSpan retryInterval, TimeSpan replyTimeout) =>
        _ = (applicationId, connector, processId, retryInterval, replyTimeout);

    public event EventHandler<DiscordStatus>? StatusChanged;
    public DiscordStatus Status => throw new NotImplementedException(StatusChanged?.ToString());
    public Task ConnectAsync(CancellationToken ct = default) => throw new NotImplementedException();
    public Task SetActivityAsync(ListeningActivity activity, CancellationToken ct = default) => throw new NotImplementedException();
    public Task ClearActivityAsync(CancellationToken ct = default) => throw new NotImplementedException();
    public Task DisconnectAsync() => throw new NotImplementedException();
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
