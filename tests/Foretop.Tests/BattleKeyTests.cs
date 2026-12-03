using System.Globalization;
using System.Text;
using Foretop.Core.Api;
using Foretop.Core.Data;
using Foretop.Core.Game;
using Foretop.Core.GameData;
using Foretop.Core.Personal;
using Foretop.Core.Replays;
using Foretop.Core.Stats;
using Microsoft.Extensions.Logging.Abstractions;

namespace Foretop.Tests;

/// <summary>
/// The battle key holds the PC's UTC offset. A battle recorded before a time-zone change must still be recognised
/// afterwards, without touching the keys already stored.
/// </summary>
public class BattleKeyTests
{
    private static string Arena(DateTime startedLocal, string enemy = "Rival_X") => $$"""
        {"matchGroup":"pvp","mapDisplayName":"45_Zigzag","playerName":"Me","dateTime":"{{startedLocal.ToString("dd.MM.yyyy HH:mm:ss", CultureInfo.InvariantCulture)}}",
         "vehicles":[{"shipId":1,"relation":0,"id":1,"name":"Me"},{"shipId":2,"relation":1,"id":2,"name":"Buddy"},
                     {"shipId":3,"relation":2,"id":3,"name":"{{enemy}}"}]}
        """;

    private static ArenaInfo Parse(string arena)
    {
        Assert.True(ArenaInfoParser.TryParse(arena, out var info, out var error), error);
        return info!;
    }

    /// <summary>An offset the PC does not have for that moment: where it was "before the time-zone change".</summary>
    private static TimeSpan OtherOffset(ArenaInfo info)
    {
        var now = TimeZoneInfo.Local.GetUtcOffset(info.StartedAt!.Value);
        return now <= TimeSpan.FromHours(10) ? now + TimeSpan.FromHours(2) : now - TimeSpan.FromHours(2);
    }

    /// <summary>The key the same roster had on a PC with <paramref name="offset"/>: written out here as the key is defined.</summary>
    private static string KeyUnder(ArenaInfo info, TimeSpan offset) => ArenaInfo.ComputeKey(
        new DateTimeOffset(DateTime.SpecifyKind(info.StartedAt!.Value, DateTimeKind.Unspecified), offset).ToString("O", CultureInfo.InvariantCulture),
        info.Vehicles);

    [Fact]
    public void The_keys_for_any_offset_hold_the_key_of_this_PC_and_of_every_other_time_zone()
    {
        var info = Parse(Arena(new DateTime(2026, 11, 14, 19, 30, 0)));
        var keys = info.KeysForAnyOffset();

        Assert.Equal(KeyUnder(info, TimeZoneInfo.Local.GetUtcOffset(info.StartedAt!.Value)), info.BattleKey); // the key is made as before
        Assert.Contains(info.BattleKey, keys);
        foreach (var offset in new[] { "-12:00", "-03:30", "00:00", "01:00", "05:45", "14:00" })
            Assert.Contains(KeyUnder(info, TimeSpan.Parse(offset, CultureInfo.InvariantCulture)), keys);
        Assert.Equal(keys.Count, keys.Distinct().Count());

        // Another battle shares none of them, and a file without a start time has its one key only.
        Assert.Empty(keys.Intersect(Parse(Arena(new DateTime(2026, 11, 14, 19, 45, 0))).KeysForAnyOffset()));
        Assert.Empty(keys.Intersect(Parse(Arena(new DateTime(2026, 11, 14, 19, 30, 0), "Someone_Else")).KeysForAnyOffset()));
        var undated = Parse("""{"matchGroup":"pvp","vehicles":[{"shipId":1,"relation":0,"id":1,"name":"Me"}]}""");
        Assert.Equal([undated.BattleKey], undated.KeysForAnyOffset());
    }

    [Fact]
    public void A_battle_recorded_before_a_time_zone_change_is_not_stored_a_second_time()
    {
        var store = new BattleHistoryStore(new Database(Path.Combine(Path.GetTempPath(), "foretop-tests", Guid.NewGuid() + ".db")));
        var arena = Arena(new DateTime(2026, 11, 14, 19, 30, 0));
        var info = Parse(arena);
        var keyThen = KeyUnder(info, OtherOffset(info));
        Assert.NotEqual(info.BattleKey, keyThen);

        // Recorded live under the offset of that day; the stored key stays as it is.
        store.Upsert(keyThen, Region.Eu, info.StartedAt, "pvp", "Zigzag", "Me", arena, "[1]", "live");
        // Its replay is opened after the time-zone change: the same file now gives another key. Before, that was a second row.
        store.Upsert(info.BattleKey, Region.Eu, info.StartedAt, "pvp", "Zigzag", "Me", arena, "[2]", "file");

        Assert.Equal(1, store.Count());
        var row = store.GetByKey(keyThen)!;
        Assert.Equal("live", row.Source);
        Assert.Equal("[1]", row.SummaryJson); // the statistics recorded live are kept, as for the same key
        Assert.Null(store.GetByKey(info.BattleKey));

        // Other battles are stored on their own: another start time, another roster, and keys that are not made from a roster.
        var later = Arena(new DateTime(2026, 11, 14, 21, 30, 0));
        store.Upsert(Parse(later).BattleKey, Region.Eu, Parse(later).StartedAt, "pvp", "Zigzag", "Me", later, null, "file");
        var other = Arena(new DateTime(2026, 11, 14, 19, 30, 0), "Someone_Else");
        store.Upsert(Parse(other).BattleKey, Region.Eu, Parse(other).StartedAt, "pvp", "Zigzag", "Me", other, null, "file");
        store.Upsert("own-key", Region.Eu, info.StartedAt, "pvp", "Zigzag", "Me", arena, null, "file");
        Assert.Equal(4, store.Count());
    }

    [Fact]
    public async Task The_replay_of_a_battle_recorded_before_a_time_zone_change_is_still_found()
    {
        var root = Path.Combine(Path.GetTempPath(), "foretop-tests", "game-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(Path.Combine(root, "replays"));
        var started = DateTime.Now.AddDays(-3);
        started = new DateTime(started.Year, started.Month, started.Day, 19, 30, 0);
        var arena = Arena(started);
        var info = Parse(arena);
        // Only the header: enough to recognise the battle. Decoding it then fails, which shows that it was found.
        var json = Encoding.UTF8.GetBytes(arena);
        File.WriteAllBytes(Path.Combine(root, "replays", "20261114_193000_a.wowsreplay"),
            [.. BitConverter.GetBytes(ReplayFile.Magic), .. BitConverter.GetBytes(1), .. BitConverter.GetBytes(json.Length), .. json]);

        // The result was stored live, under the offset the PC had then (key and start time).
        var then = OtherOffset(info);
        var startedThen = new DateTimeOffset(DateTime.SpecifyKind(started, DateTimeKind.Unspecified), then);
        var store = new BattleResultStore(new Database(Path.Combine(Path.GetTempPath(), "foretop-tests", Guid.NewGuid() + ".db")));
        var key = KeyUnder(info, then);
        store.Upsert(new BattleResult(key, Region.Eu, 549692505, "pvp", 1, startedThen, startedThen.AddMinutes(20),
            ResultStatus.Ok, null, new StatTotals(1, 1, 0, 0, 1000, 100, 0, 1, 0), startedThen.AddMinutes(25)));
        var enricher = new PersonalEnricher(store, new ReplayLibrary(() => root, new ShipDataStore(Path.Combine(root, "data"), () => root)), NullLogger.Instance);

        await enricher.RunAsync();

        // Before: "no replay of this battle was found (replays off, or deleted)".
        Assert.StartsWith("the replay could not be read", store.Get(key)!.Extras?.ReplayNote);
    }
}
