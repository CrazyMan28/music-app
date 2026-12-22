using MusicApp.Core.Sync;
using MusicApp.Core.Sync.Client;
using MusicApp.Core.Sync.Hub;
using MusicApp.Core.Tests.Support;

namespace MusicApp.Core.Tests.Sync;

/// <summary>Closing the hub waits for requests in flight, so nothing runs against a closed store.</summary>
public sealed class HubShutdownTests
{
    [Fact]
    public async Task Disposing_waits_for_a_request_still_writing_and_leaves_no_failed_task_behind()
    {
        using var dir = new TempDir();
        using var committing = new ManualResetEventSlim();
        var finished = false;
        var unobserved = 0;
        void Count(object? s, UnobservedTaskExceptionEventArgs e) => Interlocked.Increment(ref unobserved);
        TaskScheduler.UnobservedTaskException += Count;
        try
        {
            var host = new HubHost(new HubConfig(dir.File("hub"), "Test hub", HubKind.Pc, 0, "127.0.0.1", BlobDirectoryOverride: dir.File("music"),
                DetectAddresses: _ => [], BlobsAreLibraryFiles: true,
                CommitBlob: async (name, commit) =>
                {
                    committing.Set();
                    await Task.Delay(3_000); // the library is busy (a sync pass holds it)
                    var result = commit();
                    finished = true;
                    return result;
                }));
            host.Start();
            var device = host.RegisterLocalDevice("PC");
            var file = dir.File("song.m4a");
            await File.WriteAllBytesAsync(file, [1, 2, 3, 4, 5]);
            using var api = new HubApi($"https://127.0.0.1:{host.Port}", host.Fingerprint, device.DeviceToken);
            var upload = Task.Run(() => api.UploadBlobAsync("dQw4w9WgXcQ.m4a", file, HubApi.Sha256Of(file)));
            Assert.True(committing.Wait(TimeSpan.FromSeconds(10)));

            host.Dispose();
            Assert.True(finished, "the hub closed its store while a request was still writing");
            try { await upload; } catch (IOException) { } // the client may or may not have had its answer

            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            Assert.Equal(0, unobserved);
        }
        finally
        {
            TaskScheduler.UnobservedTaskException -= Count;
        }
    }
}
