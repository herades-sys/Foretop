using System.Text.Json;
using Foretop.Core.Data;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Foretop.Core.Stats;

/// <summary>Expected per-battle values for one ship, from wows-numbers. WinRate is in percent.</summary>
public sealed record ExpectedValues(double AvgDamage, double AvgFrags, double WinRate);

public enum PrBand
{
    None,
    Bad,
    BelowAverage,
    Average,
    Good,
    VeryGood,
    Great,
    Unicum,
    SuperUnicum,
}

/// <summary>
/// Personal Rating as defined by wows-numbers.com (third-party). Ships without expected
/// values are left out of both the actual and the expected sums.
/// </summary>
public static class PersonalRating
{
    /// <summary>
    /// The rating is for Random battles only: the expected values it compares with are averages of Random battles, so
    /// a Co-op battle (nearly always won, against bots) or a Ranked battle measured against them says nothing. Ratings
    /// stored for other battle types by earlier versions stay in the database but are not shown or summed.
    /// </summary>
    public static bool AppliesTo(string? mode) => mode == ResultModes.Random;

    public static double? Compute(IEnumerable<(long ShipId, StatTotals Totals)> ships, IReadOnlyDictionary<long, ExpectedValues> expected)
    {
        double dmg = 0, wins = 0, frags = 0, expDmg = 0, expWins = 0, expFrags = 0;
        long battles = 0;
        foreach (var (shipId, t) in ships)
        {
            if (t.Battles <= 0 || !expected.TryGetValue(shipId, out var e)) continue;
            battles += t.Battles;
            dmg += t.Damage;
            wins += t.Wins;
            frags += t.Frags;
            expDmg += e.AvgDamage * t.Battles;
            expWins += e.WinRate / 100.0 * t.Battles;
            expFrags += e.AvgFrags * t.Battles;
        }

        return FromSums(dmg, frags, wins, expDmg, expFrags, expWins, battles);
    }

    /// <summary>
    /// The rating of one battle and the expected values it is measured against (damage, kills, win rate), which are
    /// kept with the battle: they change from day to day, and the rating must stay explainable. Null when there are no
    /// expected values for the ship.
    /// </summary>
    public static (double? Rating, double[] Expected)? OfBattle(long shipId, StatTotals battle, IReadOnlyDictionary<long, ExpectedValues> expected) =>
        expected.TryGetValue(shipId, out var e)
            ? (Compute([(shipId, battle)], expected), [e.AvgDamage, e.AvgFrags, e.WinRate])
            : null;

    /// <summary>
    /// The wows-numbers formula on summed values: actual damage, kills and wins against the expected ones for the same
    /// battles. The only place the formula is written: per-ship totals, a period of own battles and the analytics sums
    /// all end here, so they cannot drift apart. Null when nothing has expected values.
    /// </summary>
    public static double? FromSums(double damage, double frags, double wins, double expDamage, double expFrags, double expWins, long battles)
    {
        if (battles == 0 || expDamage <= 0 || expFrags <= 0 || expWins <= 0) return null;

        var nDmg = Math.Max(0, (damage / expDamage - 0.4) / 0.6);
        var nFrags = Math.Max(0, (frags / expFrags - 0.1) / 0.9);
        var nWins = Math.Max(0, (wins / expWins - 0.7) / 0.3);
        return 700 * nDmg + 300 * nFrags + 150 * nWins;
    }

    /// <summary>Actual damage ÷ expected damage over ships with expected values; 1.0 = average for those ships.</summary>
    public static double? DamageRatio(IEnumerable<(long ShipId, StatTotals Totals)> ships, IReadOnlyDictionary<long, ExpectedValues> expected)
    {
        double dmg = 0, exp = 0;
        foreach (var (shipId, t) in ships)
        {
            if (t.Battles <= 0 || !expected.TryGetValue(shipId, out var e)) continue;
            dmg += t.Damage;
            exp += e.AvgDamage * t.Battles;
        }
        return exp > 0 ? dmg / exp : null;
    }

    public static PrBand Band(double? pr) => pr switch
    {
        null => PrBand.None,
        < 750 => PrBand.Bad,
        < 1100 => PrBand.BelowAverage,
        < 1350 => PrBand.Average,
        < 1550 => PrBand.Good,
        < 1750 => PrBand.VeryGood,
        < 2100 => PrBand.Great,
        < 2450 => PrBand.Unicum,
        _ => PrBand.SuperUnicum,
    };

    public static string BandLabel(PrBand band) => band switch
    {
        PrBand.Bad => "Bad",
        PrBand.BelowAverage => "Below average",
        PrBand.Average => "Average",
        PrBand.Good => "Good",
        PrBand.VeryGood => "Very good",
        PrBand.Great => "Great",
        PrBand.Unicum => "Unicum",
        PrBand.SuperUnicum => "Super unicum",
        _ => "—",
    };
}

/// <summary>Downloads and caches the wows-numbers expected values (refreshed daily).</summary>
public sealed class ExpectedValuesProvider(HttpClient http, KvStore kv, ILogger<ExpectedValuesProvider>? log = null, TimeProvider? time = null)
{
    public const string SourceUrl = "https://api.wows-numbers.com/personal/rating/expected/json/";
    private const string KvKey = "pr_expected_json";
    private static readonly TimeSpan MaxAge = TimeSpan.FromHours(24);
    /// <summary>
    /// After a failed download the next one is not tried for this long: while wows-numbers cannot be reached, every
    /// battle and profile load would otherwise wait for the download to time out before any ship statistics start.
    /// </summary>
    internal static readonly TimeSpan RetryAfterFailure = TimeSpan.FromMinutes(15);
    private readonly ILogger _log = (ILogger?)log ?? NullLogger.Instance;
    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly SemaphoreSlim _lock = new(1, 1);
    private IReadOnlyDictionary<long, ExpectedValues>? _values;
    private DateTimeOffset _loadedAt;
    /// <summary>UTC ticks of the latest failed download; 0 when the latest one worked or none was tried.</summary>
    private long _failedAtTicks;

    public DateTimeOffset? DataTime { get; private set; }

    private bool FailedRecently
    {
        get
        {
            var at = Volatile.Read(ref _failedAtTicks);
            return at != 0 && _time.GetUtcNow().UtcTicks - at < RetryAfterFailure.Ticks;
        }
    }

    public async Task<IReadOnlyDictionary<long, ExpectedValues>> GetAsync(CancellationToken ct)
    {
        // The table in memory is used while it is fresh, and an older one for as long as a new download is not due.
        if (_values is not null && (_time.GetUtcNow() - _loadedAt < MaxAge || FailedRecently)) return _values;

        await _lock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_values is not null && (_time.GetUtcNow() - _loadedAt < MaxAge || FailedRecently)) return _values;

            var cached = kv.Get(KvKey);
            if (cached is { } c && _time.GetUtcNow() - c.UpdatedAt < MaxAge && TryParse(c.Value, out var fresh))
                return Remember(fresh, c.UpdatedAt);

            if (!FailedRecently)
            {
                try
                {
                    using var req = new HttpRequestMessage(HttpMethod.Get, SourceUrl);
                    using var resp = await http.SendAsync(req, ct).ConfigureAwait(false);
                    resp.EnsureSuccessStatusCode();
                    var json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                    if (TryParse(json, out var parsed))
                    {
                        kv.Set(KvKey, json);
                        Volatile.Write(ref _failedAtTicks, 0);
                        _log.LogInformation("PR expected values updated: {Count} ships", parsed.Count);
                        return Remember(parsed, _time.GetUtcNow());
                    }
                    _log.LogWarning("PR expected values response could not be parsed; not asking again for {Minutes} minutes",
                        (int)RetryAfterFailure.TotalMinutes);
                }
                catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
                {
                    _log.LogWarning(ex, "Could not download PR expected values; using cached copy if any, not asking again for {Minutes} minutes",
                        (int)RetryAfterFailure.TotalMinutes);
                }
                // Reached only after a failed download (a caller that gave up leaves through its own exception).
                Volatile.Write(ref _failedAtTicks, _time.GetUtcNow().UtcTicks);
            }

            if (cached is { } stale && TryParse(stale.Value, out var old)) return Remember(old, stale.UpdatedAt);
            return _values ?? new Dictionary<long, ExpectedValues>();
        }
        finally
        {
            _lock.Release();
        }
    }

    private IReadOnlyDictionary<long, ExpectedValues> Remember(Dictionary<long, ExpectedValues> v, DateTimeOffset at)
    {
        _values = v;
        _loadedAt = at;
        return v;
    }

    /// <summary>Format: {"time": unix, "data": {"shipId": {average_damage_dealt, average_frags, win_rate} | []}}.</summary>
    internal bool TryParse(string json, out Dictionary<long, ExpectedValues> values)
    {
        values = new Dictionary<long, ExpectedValues>();
        try
        {
            using var doc = JsonDocument.Parse(json);
            // Valid JSON of another shape (an error page as a string, an array) is a failed download, not a crash.
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return false;
            if (doc.RootElement.TryGetProperty("time", out var t) && t.ValueKind == JsonValueKind.Number && t.TryGetInt64(out var unix)
                && unix is >= 0 and < 32_503_680_000) // up to the year 3000: FromUnixTimeSeconds throws beyond its range
                DataTime = DateTimeOffset.FromUnixTimeSeconds(unix);
            if (!doc.RootElement.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object) return false;
            foreach (var p in data.EnumerateObject())
            {
                if (p.Value.ValueKind != JsonValueKind.Object || !long.TryParse(p.Name, out var id)) continue;
                if (p.Value.TryGetProperty("average_damage_dealt", out var d) && d.ValueKind == JsonValueKind.Number &&
                    p.Value.TryGetProperty("average_frags", out var f) && f.ValueKind == JsonValueKind.Number &&
                    p.Value.TryGetProperty("win_rate", out var w) && w.ValueKind == JsonValueKind.Number)
                    values[id] = new ExpectedValues(d.GetDouble(), f.GetDouble(), w.GetDouble()); // ships with nulls are left out
            }
            return values.Count > 0;
        }
        catch (JsonException)
        {
            return false;
        }
    }
}
