namespace MusicApp.Core.Sync.Client;

/// <summary>
/// Finds which of a hub's addresses answers right now (ConnectionSelector.kt): the last good address
/// first, then all the others at once; the first that answers as the right hub (matching hub id) wins.
/// Unreachable, refused and wrong-certificate addresses all just mean "not this one".
/// </summary>
public sealed class ConnectionSelector(Func<HubAddress, CancellationToken, Task<HubInfo?>> probe, TimeSpan? timeout = null)
{
    private readonly TimeSpan _timeout = timeout ?? TimeSpan.FromMilliseconds(2_500);

    public async Task<HubAddress?> SelectAsync(IReadOnlyList<HubAddress> addresses, string expectedHubId, HubAddress? lastGood = null, CancellationToken ct = default)
    {
        var candidates = addresses.Distinct().ToList();
        if (candidates.Count == 0) return null;
        if (lastGood != null && candidates.Contains(lastGood) && await ReachesAsync(lastGood, expectedHubId, ct).ConfigureAwait(false)) return lastGood;
        return await FirstReachableAsync(candidates.Where(a => a != lastGood).ToList(), expectedHubId, ct).ConfigureAwait(false);
    }

    private async Task<bool> ReachesAsync(HubAddress address, string expectedHubId, CancellationToken ct)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(_timeout);
        try
        {
            var probing = probe(address, cts.Token);
            var finished = await Task.WhenAny(probing, Task.Delay(Timeout.Infinite, cts.Token)).ConfigureAwait(false);
            if (finished != probing) return false;
            return (await probing.ConfigureAwait(false))?.HubId == expectedHubId;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return false;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            return false;
        }
    }

    private async Task<HubAddress?> FirstReachableAsync(List<HubAddress> candidates, string expectedHubId, CancellationToken ct)
    {
        if (candidates.Count == 0) return null;
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var pending = candidates.Select(async a => await ReachesAsync(a, expectedHubId, cts.Token).ConfigureAwait(false) ? a : null).ToList();
        try
        {
            while (pending.Count > 0)
            {
                var done = await Task.WhenAny(pending).ConfigureAwait(false);
                pending.Remove(done);
                if (await done.ConfigureAwait(false) is { } winner) return winner;
            }
            ct.ThrowIfCancellationRequested();
            return null;
        }
        finally
        {
            await cts.CancelAsync().ConfigureAwait(false); // the others stop probing
        }
    }
}
