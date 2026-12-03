using Foretop.Core.GameData;

namespace Foretop.Tests;

/// <summary>The game's file index (about 400,000 entries) is let go after a while without use and read again on demand.</summary>
public class FileIndexReleaseTests
{
    private static ShipDataStore NewStore(TimeSpan idle)
    {
        var root = ReplayTests.FakeGame(("100", true));
        return new ShipDataStore(Path.Combine(root, "data"), () => root) { IndexIdleRelease = idle };
    }

    private static async Task<bool> Eventually(Func<bool> condition, int seconds = 10)
    {
        for (var i = 0; i < seconds * 50 && !condition(); i++) await Task.Delay(20);
        return condition();
    }

    [Fact]
    public async Task The_file_index_is_released_after_a_time_without_use_and_read_again_when_needed()
    {
        var store = NewStore(TimeSpan.FromMilliseconds(100));
        Assert.False(store.IndexLoaded);

        Assert.True(await store.WithFileSystemAsync(fs => fs.Exists("a.txt")));
        Assert.True(store.IndexLoaded); // kept for the next use: before, for as long as Foretop ran

        Assert.True(await Eventually(() => !store.IndexLoaded), "the index was still in memory after 10 s without use");

        // The next user gets a working index again, and that one is released in its turn.
        Assert.Equal(1, await store.WithFileSystemAsync(fs => fs.Count));
        Assert.True(store.IndexLoaded);
        Assert.True(await Eventually(() => !store.IndexLoaded));
    }

    [Fact]
    public async Task The_file_index_is_not_released_while_somebody_works_with_it()
    {
        var store = NewStore(TimeSpan.FromMilliseconds(50));
        using var working = new ManualResetEventSlim();
        using var finish = new ManualResetEventSlim();

        // A long read (a large replay): it holds the index for many idle periods.
        var work = store.WithFileSystemAsync(fs =>
        {
            working.Set();
            finish.Wait(TimeSpan.FromSeconds(30));
            return fs.Exists("a.txt") ? fs.Count : -1;
        });
        Assert.True(working.Wait(TimeSpan.FromSeconds(10)));
        await Task.Delay(500);
        Assert.True(store.IndexLoaded);

        // Others queue up behind it meanwhile and each gets the index too.
        var others = Enumerable.Range(0, 8).Select(_ => store.WithFileSystemAsync(fs => fs.Count)).ToList();
        finish.Set();
        Assert.Equal(1, await work);
        Assert.All(await Task.WhenAll(others), count => Assert.Equal(1, count));

        // Only once nobody has used it for the idle time does it go.
        Assert.True(await Eventually(() => !store.IndexLoaded));
    }

    [Fact]
    public async Task Use_and_release_at_the_same_moment_never_hand_out_a_missing_index()
    {
        // The idle time is so short that the release keeps firing between and during the uses.
        var store = NewStore(TimeSpan.FromMilliseconds(1));
        var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(async () =>
        {
            var ok = 0;
            for (var i = 0; i < 100; i++)
            {
                if (await store.WithFileSystemAsync(fs => { Thread.SpinWait(2000); return fs.Exists("a.txt"); })) ok++;
                if (i % 10 == 0) await Task.Delay(3);
            }
            return ok;
        })));

        Assert.All(results, ok => Assert.Equal(100, ok));
        Assert.True(await Eventually(() => !store.IndexLoaded));
    }
}
