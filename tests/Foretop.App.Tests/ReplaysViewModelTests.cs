using Foretop.App.ViewModels;
using Foretop.Core.Replays;

namespace Foretop.App.Tests;

[Collection("App")]
public class ReplaysViewModelTests(AppFixture app)
{
    private static ReplayRow Row(string name) =>
        new(new ReplayEntry(name + ".wowsreplay", new DateTime(2026, 12, 1, 20, 0, 0), name, "PASB001-Test-Ship", "pvp", "Tester", 1_000_000),
            "01/12/2026 20:00", name, "Test Ship", "Random battle", "1.0 MB");

    /// <summary>A decoded replay with nothing in it: enough for the page to show it.</summary>
    private static (ReplayData Data, MapAssets Map) Replay(string name) => (new ReplayData
    {
        MapSpace = "spaces/" + name, MapDisplayName = name, PlayerName = "Tester", PlayerVehicle = "PASB001-Test-Ship", MatchGroup = "pvp", Scenario = "",
        Duration = 600, Players = [], Tracks = new Dictionary<int, List<TrackPoint>>(), Seen = new Dictionary<int, List<Visibility>>(),
        Health = new Dictionary<int, List<ValuePoint>>(), MaxHealth = new Dictionary<int, float>(), Deaths = [], Zones = [], Smokes = [], TimeLeft = [], Warnings = [],
    }, new MapAssets(null, null, MapBounds.Default, "spaces/" + name));

    /// <summary>A page whose replays are read when the test says so: "long" and "short" by file name.</summary>
    private (ReplaysViewModel Vm, TaskCompletionSource<(ReplayData Data, MapAssets Map)> Long, TaskCompletionSource<(ReplayData Data, MapAssets Map)> Short) Page()
    {
        var slow = new TaskCompletionSource<(ReplayData Data, MapAssets Map)>();
        var fast = new TaskCompletionSource<(ReplayData Data, MapAssets Map)>();
        var vm = new ReplaysViewModel(app.Host) { Opener = path => path.StartsWith("long", StringComparison.Ordinal) ? slow.Task : fast.Task };
        return (vm, slow, fast);
    }

    [Fact]
    public Task The_replay_asked_for_last_is_shown_when_an_earlier_one_takes_longer_to_read() => app.OnUi(async () =>
    {
        var (vm, slow, fast) = Page();
        var (longReplay, shortReplay) = (Replay("long"), Replay("short"));

        // Double-click a long replay, then at once a short one (the list then has the short one selected).
        var first = vm.OpenCommand.ExecuteAsync(Row("long"));
        var second = vm.OpenCommand.ExecuteAsync(Row("short"));
        Assert.True(vm.IsOpening);

        fast.SetResult(shortReplay);
        await second;
        Assert.Same(shortReplay.Data, vm.Scene!.Data);
        Assert.False(vm.IsOpening);

        // The long one is ready only now. Before, it replaced the short one on the page.
        slow.SetResult(longReplay);
        await first;
        Assert.Same(shortReplay.Data, vm.Scene!.Data);
        Assert.StartsWith("short", vm.Title, StringComparison.OrdinalIgnoreCase);
        Assert.False(vm.IsOpening);
        Assert.Null(vm.Message);
    });

    [Fact]
    public Task An_earlier_replay_that_finishes_or_fails_meanwhile_leaves_the_page_waiting_for_the_last_one() => app.OnUi(async () =>
    {
        var (vm, slow, fast) = Page();
        var shortReplay = Replay("short");
        var first = vm.OpenCommand.ExecuteAsync(Row("short"));
        var second = vm.OpenCommand.ExecuteAsync(Row("long"));

        // The first one is read while the second is still on its way: it is not shown, and the page keeps waiting.
        fast.SetResult(shortReplay);
        await first;
        Assert.Null(vm.Scene);
        Assert.True(vm.IsOpening);

        // The last one cannot be read: its reason is shown, and nothing of the first.
        slow.SetException(new InvalidDataException("The replay could not be decoded: unexpected end of the file"));
        await second;
        Assert.Null(vm.Scene);
        Assert.False(vm.IsOpening);
        Assert.Equal("This replay could not be opened: The replay could not be decoded: unexpected end of the file", vm.Message);
    });

    [Fact]
    public Task An_earlier_replay_that_fails_late_does_not_put_its_message_over_the_replay_shown() => app.OnUi(async () =>
    {
        var (vm, slow, fast) = Page();
        var shortReplay = Replay("short");
        var first = vm.OpenCommand.ExecuteAsync(Row("long"));
        var second = vm.OpenCommand.ExecuteAsync(Row("short"));
        fast.SetResult(shortReplay);
        await second;

        slow.SetException(new InvalidDataException("The replay could not be decoded: unexpected end of the file"));
        await first;
        Assert.Same(shortReplay.Data, vm.Scene!.Data);
        Assert.Null(vm.Message);
        Assert.False(vm.IsOpening);
    });
}
