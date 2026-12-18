using System.Globalization;
using System.Text.Json;
using Foretop.Core.Api;
using Foretop.Core.Data;
using Foretop.Core.Settings;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Foretop.Core.Stats;

public sealed record PlayerRequest(string Name, int Relation, long ShipId, bool IsBot);

/// <summary>
/// Loads statistics for a set of players, cache first, and publishes each player's state as it
/// changes so the UI can fill rows progressively. Order: IDs → account totals → (clans and their leagues ‖ ship
/// stats + PR) → recent activity.
/// </summary>
public sealed class PlayerStatsService
{
    private const string KindAccount = "account_info";
    private const string KindShips = "ship_stats";
    private const string KindClan = "clan";
    private static readonly TimeSpan NotFoundRetry = TimeSpan.FromDays(1);

    private readonly WgApiClient _api;
    private readonly ApiCache _cache;
    private readonly AccountStore _accounts;
    private readonly SnapshotStore _snapshots;
    private readonly ExpectedValuesProvider _expected;
    private readonly Func<AppSettings> _settings;
    private readonly ILogger _log;

    public PlayerStatsService(WgApiClient api, ApiCache cache, AccountStore accounts, SnapshotStore snapshots,
        ExpectedValuesProvider expected, Func<AppSettings> settings, ILogger<PlayerStatsService>? log = null)
    {
        _api = api;
        _cache = cache;
        _accounts = accounts;
        _snapshots = snapshots;
        _expected = expected;
        _settings = settings;
        _log = (ILogger?)log ?? NullLogger.Instance;
    }

    /// <summary>
    /// Ships whose statistics are never shown (ships in testing). Their per-ship results are dropped before anything
    /// is derived from them: no ship row, no current-ship values, and they do not count towards PR.
    /// </summary>
    public Func<long, bool>? IsTestShip { get; set; }

    /// <summary>Tier of a ship (null when unknown); needed for the tier-filtered totals.</summary>
    public Func<long, int?>? ShipTier { get; set; }

    /// <summary>
    /// Karma for account IDs (WoWS Karma); null or <see cref="AppSettings.ShowWowsKarma"/> off: not asked. Looked up for
    /// every known player, hidden profiles too, in parallel with the statistics.
    /// </summary>
    public Func<Region, IReadOnlyCollection<long>, CancellationToken, Task<IReadOnlyDictionary<long, Karma.KarmaInfo>>>? KarmaLookup { get; set; }

    /// <summary>
    /// Clan Battles leagues for clan IDs (Wargaming's clan site); null or <see cref="AppSettings.ShowClanLeagues"/> off:
    /// not asked. Asked once the clans of the players are known; it never fails the load.
    /// </summary>
    public Func<Region, IReadOnlyCollection<long>, CancellationToken, Task<IReadOnlyDictionary<long, Clans.ClanLeague>>>? ClanLeagueLookup { get; set; }

    /// <summary>(session key, new state). Raised from background threads.</summary>
    public event Action<string, PlayerSummary>? PlayerUpdated;

    /// <param name="withExtras">False leaves out what only a battle table and a profile show: karma (a third party is
    /// asked about every player) and the clans' leagues. The table of Player Search loads its rows that way.</param>
    /// <param name="ownFresh">The local player (<see cref="PlayerRequest.Relation"/> 0) is asked for and not taken
    /// from the cache: their own statistics change with every battle they play, and a battle that starts is the next
    /// one. The others still come from the cache. While the API cannot be reached, the cached copy is shown, marked
    /// as such, like any other.</param>
    public async Task<IReadOnlyList<PlayerSummary>> LoadAsync(
        string sessionKey, Region region, IReadOnlyList<PlayerRequest> players, RequestPriority priority,
        CancellationToken ct, bool forceRefresh = false, bool withExtras = true, bool ownFresh = false)
    {
        bool Forced(PlayerRequest p) => forceRefresh || (ownFresh && p.Relation == 0);

        var state = new Dictionary<string, PlayerSummary>(StringComparer.OrdinalIgnoreCase);
        var gate = new object();
        // Changes not announced yet, oldest first, and whether a thread is announcing them right now.
        var unsent = new Queue<PlayerSummary>();
        var sending = false;

        void Set(string name, Func<PlayerSummary, PlayerSummary> change)
        {
            lock (gate)
            {
                var updated = change(state[name]);
                state[name] = updated;
                unsent.Enqueue(updated);
                if (sending) return; // the thread announcing right now takes this one too, after the ones before it
                sending = true;
            }
            // Announced outside the lock (subscribers run their own code), but one at a time and in the order the changes
            // were made. With every caller announcing its own change, two changes to one player (clan tag and ship
            // statistics, say) could arrive the wrong way round and leave the row on the older state for good.
            try
            {
                while (true)
                {
                    PlayerSummary next;
                    lock (gate)
                    {
                        if (unsent.Count == 0)
                        {
                            sending = false;
                            return;
                        }
                        next = unsent.Dequeue();
                    }
                    PlayerUpdated?.Invoke(sessionKey, next);
                }
            }
            catch
            {
                lock (gate) sending = false; // a subscriber threw: the next change announces what is still waiting
                throw;
            }
        }

        foreach (var p in players)
        {
            state[p.Name] = new PlayerSummary
            {
                Name = p.Name, Relation = p.Relation, ShipId = p.ShipId, IsBot = p.IsBot,
                State = p.IsBot ? LoadState.Bot : LoadState.Resolving,
                StatusText = p.IsBot ? "Bot" : "Looking up player…",
            };
            PlayerUpdated?.Invoke(sessionKey, state[p.Name]);
        }

        var humans = players.Where(p => !p.IsBot).ToList();
        if (humans.Count == 0) return Snapshot();

        try
        {
            // 1. Nicknames → account IDs.
            var (ids, offline) = await ResolveIdsAsync(region, humans.Select(h => h.Name).ToList(), priority, ct).ConfigureAwait(false);
            foreach (var h in humans)
            {
                if (ids.TryGetValue(h.Name, out var id))
                    Set(h.Name, s => s with { AccountId = id, State = LoadState.LoadingStats, StatusText = "Loading statistics…" });
                else if (offline)
                    Set(h.Name, s => s with { State = LoadState.Error, StatusText = OfflineText });
                else
                    Set(h.Name, s => s with { State = LoadState.NotFound, StatusText = "Player not found on " + Regions.Label(region) });
            }

            var known = humans.Where(h => ids.ContainsKey(h.Name)).ToList();
            if (known.Count == 0) return Snapshot();

            // Karma (third party, optional) runs beside everything below; it never fails the load.
            var karmaTask = Task.CompletedTask;
            if (withExtras && KarmaLookup is { } karmaLookup && _settings().ShowWowsKarma)
            {
                karmaTask = karmaLookup(region, known.Select(h => ids[h.Name]).ToList(), ct).ContinueWith(t =>
                {
                    if (t.IsCompletedSuccessfully)
                    {
                        foreach (var h in known)
                            if (t.Result.TryGetValue(ids[h.Name], out var k)) Set(h.Name, s => s with { Karma = k });
                    }
                    else if (t.IsFaulted)
                    {
                        _log.LogWarning(t.Exception?.GetBaseException(), "Karma lookup failed");
                    }
                }, TaskScheduler.Default);
            }

            // 2. Account totals, one batched call for everything not cached.
            var forced = known.Where(Forced).Select(h => ids[h.Name]).ToHashSet();
            var infos = await GetAccountInfosAsync(region, known.Select(h => ids[h.Name]).ToList(), priority, forced, ct)
                .ConfigureAwait(false);
            foreach (var h in known)
            {
                var id = ids[h.Name];
                if (infos.TryGetValue(id, out var unavailable) && unavailable is { Unavailable: true })
                {
                    Set(h.Name, s => s with { State = LoadState.Error, StatusText = "Statistics unavailable: the Wargaming API is not reachable and this player is not cached" });
                    continue;
                }
                if (!infos.TryGetValue(id, out var info) || info is null)
                {
                    Set(h.Name, s => s with { State = LoadState.NotFound, StatusText = "Account has no data" });
                    continue;
                }

                var overall = StatTotals.From(info.Dto.Statistics?.Pvp);
                RecentStats? r7 = null, r28 = null;
                if (overall is not null)
                {
                    // The API has no recent-stats endpoint any more (account/statsbydate returns
                    // METHOD_NOT_FOUND since at least 2026-11), so recent activity comes from our own snapshots.
                    _snapshots.AddIfChanged(region, id, overall);
                    (r7, r28) = RecentFromSnapshots(_snapshots.GetAll(region, id), overall);
                }
                Set(h.Name, s => s with
                {
                    Recent7 = r7,
                    Recent28 = r28,
                    CreatedAt = FromUnix(info.Dto.CreatedAt),
                    LastBattleAt = FromUnix(info.Dto.LastBattleTime),
                    ServiceLevel = info.Dto.LevelingTier > 0 ? info.Dto.LevelingTier : null,
                    Hidden = info.Dto.HiddenProfile,
                    Overall = overall,
                    Ranked = GameModes.AccountTotals(info.Dto.Statistics, GameMode.Ranked),
                    StatsFetchedAt = info.FetchedAt,
                    StaleData = info.Stale,
                    State = info.Dto.HiddenProfile ? LoadState.Hidden : LoadState.LoadingShips,
                    StatusText = info.Dto.HiddenProfile ? "Profile hidden by the player" : "Loading ship statistics…",
                });
            }

            // Not the players marked unavailable above: with the API unreachable their ship statistics would only cost a
            // failed request each, and replace the explanation in the row by a bare error text.
            var visible = known.Where(h => infos.TryGetValue(ids[h.Name], out var i) && i is { Unavailable: false } && !i.Dto.HiddenProfile).ToList();

            // 3 ‖ 4. Clans (one batched call, then the clans' leagues) in parallel with per-player ship stats.
            var clanTask = ClansAsync(known.Select(h => (h.Name, Id: ids[h.Name])).ToList());

            var expected = await _expected.GetAsync(ct).ConfigureAwait(false);
            var shipTasks = visible.Select(async h =>
            {
                var id = ids[h.Name];
                try
                {
                    var (ships, shipsStale) = await GetShipStatsAsync(region, id, priority, Forced(h), ct).ConfigureAwait(false);
                    var perf = ships
                        .Select(x => (x.ShipId, Totals: StatTotals.From(x.Pvp), x.LastBattleTime))
                        .Where(x => x.Totals is { Battles: > 0 } && IsTestShip?.Invoke(x.ShipId) != true)
                        .Select(x => new ShipPerformance(x.ShipId, x.Totals!,
                            PersonalRating.Compute([(x.ShipId, x.Totals!)], expected), FromUnix(x.LastBattleTime)))
                        .OrderByDescending(x => x.Totals.Battles)
                        .ToList();
                    var pairs = perf.Select(x => (x.ShipId, x.Totals)).ToList();
                    var pr = PersonalRating.Compute(pairs, expected);
                    var current = perf.FirstOrDefault(x => x.ShipId == h.ShipId);
                    var modes = OtherModes(ships, infos[id]?.Dto.Statistics, h.ShipId);
                    Set(h.Name, s => s with
                    {
                        Modes = modes,
                        Ships = perf,
                        ByTier = ShipTier is { } tierOf ? TierFilter.ComputeAll(perf, tierOf, expected) : null,
                        Pr = pr,
                        DamageRatio = PersonalRating.DamageRatio(pairs, expected),
                        CurrentShip = current?.Totals,
                        ShipPr = current?.Pr,
                        ShipDamageRatio = current is null ? null : PersonalRating.DamageRatio([(current.ShipId, current.Totals)], expected),
                        StaleData = s.StaleData || shipsStale,
                        State = LoadState.Ready,
                        StatusText = s.StaleData || shipsStale ? OfflineDataText : null,
                    });
                }
                catch (Exception ex) when (ex is JsonException or WgApiException { Kind: not WgErrorKind.Configuration })
                {
                    _log.LogWarning(ex, "Ship stats for {Name} failed", h.Name);
                    Set(h.Name, s => s with { State = LoadState.Error, StatusText = ex.Message });
                }
            }).ToList();

            await Task.WhenAll(shipTasks).ConfigureAwait(false);
            await clanTask.ConfigureAwait(false);
            await karmaTask.ConfigureAwait(false);
        }
        catch (WgApiException ex) when (ex.Kind == WgErrorKind.Configuration)
        {
            _log.LogWarning("Stopping load: {Error}", ex.Message);
            foreach (var h in humans)
                Set(h.Name, s => s.State is LoadState.Ready or LoadState.Hidden or LoadState.NotFound
                    ? s
                    : s with { State = LoadState.Error, StatusText = ex.Message });
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Any other failure (API, unexpected JSON): finish with what we have instead of leaving rows spinning.
            _log.LogWarning(ex, "Stats load failed");
            foreach (var h in humans)
                Set(h.Name, s => s.State is LoadState.Ready or LoadState.Hidden or LoadState.NotFound
                    ? s
                    : s with { State = LoadState.Error, StatusText = ex.Message });
        }

        return Snapshot();

        IReadOnlyList<PlayerSummary> Snapshot()
        {
            lock (gate) return players.Select(p => state[p.Name]).ToList();
        }

        // Clan tags, then the Clan Battles league of each clan. Neither fails the load: a failed lookup is logged and
        // the rows stay without the tag or without its colour.
        async Task ClansAsync(List<(string Name, long Id)> accounts)
        {
            Dictionary<long, ClanRef?> clans;
            try
            {
                clans = await LoadClansAsync(region, accounts.Select(a => a.Id).ToList(), priority, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception ex)
            {
                _log.LogWarning(ex, "Clan lookup failed");
                return;
            }
            foreach (var (name, id) in accounts)
                if (clans.TryGetValue(id, out var clan) && clan is not null)
                    Set(name, s => s with { ClanTag = clan.Tag });

            if (!withExtras || ClanLeagueLookup is not { } leagueLookup || !_settings().ShowClanLeagues) return;
            var clanIds = clans.Values.Where(c => c is { ClanId: > 0 }).Select(c => c!.ClanId).Distinct().ToList();
            if (clanIds.Count == 0) return;
            IReadOnlyDictionary<long, Clans.ClanLeague> leagues;
            try
            {
                leagues = await leagueLookup(region, clanIds, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception ex)
            {
                _log.LogWarning(ex, "Clan league lookup failed");
                return;
            }
            foreach (var (name, id) in accounts)
                if (clans.TryGetValue(id, out var clan) && clan is not null && leagues.TryGetValue(clan.ClanId, out var league))
                    Set(name, s => s with { ClanLeague = league });
        }
    }

    // ------------------------------------------------------------------ steps

    private static readonly IReadOnlyDictionary<long, ExpectedValues> NoExpected = new Dictionary<long, ExpectedValues>();

    /// <summary>Ranked, Co-op and Operations: account totals, the battle's ship and per-tier totals (no PR outside Random).</summary>
    private Dictionary<GameMode, ModeStats> OtherModes(List<ShipStatsDto> ships, AccountStatisticsDto? account, long currentShipId)
    {
        var result = new Dictionary<GameMode, ModeStats>();
        foreach (var mode in GameModes.All.Where(m => m != GameMode.Random))
        {
            var perf = ships
                .Select(x => (x.ShipId, Totals: GameModes.ShipTotals(x, mode)))
                .Where(x => x.Totals is { Battles: > 0 } && IsTestShip?.Invoke(x.ShipId) != true)
                .Select(x => new ShipPerformance(x.ShipId, x.Totals!, null, null))
                .ToList();
            result[mode] = new ModeStats(
                GameModes.AccountTotals(account, mode),
                perf.FirstOrDefault(x => x.ShipId == currentShipId)?.Totals,
                ShipTier is { } tierOf ? TierFilter.ComputeAll(perf, tierOf, NoExpected) : null);
        }
        return result;
    }

    private const string OfflineText = "Wargaming API unreachable and nothing cached for this player";
    private const string OfflineDataText = "Wargaming API unreachable — showing the last cached statistics";

    /// <summary>Nickname → ID. When the API is unreachable, any cached ID (however old) is used and Offline is true.</summary>
    private async Task<(Dictionary<string, long> Ids, bool Offline)> ResolveIdsAsync(
        Region region, List<string> names, RequestPriority priority, CancellationToken ct)
    {
        var s = _settings();
        var result = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        var cached = _accounts.Get(region, names);
        var missing = new List<string>();
        foreach (var n in names)
        {
            if (cached.TryGetValue(n, out var c))
            {
                var age = DateTimeOffset.UtcNow - c.ResolvedAt;
                if (c.AccountId is long id && age < TimeSpan.FromDays(s.AccountIdCacheDays)) { result[n] = id; continue; }
                if (c.AccountId is null && age < NotFoundRetry) continue;
            }
            missing.Add(n);
        }

        if (missing.Count == 0) return (result, false);
        Dictionary<string, AccountListEntryDto> found;
        try
        {
            found = await _api.ResolveNicknamesAsync(region, missing, priority, ct).ConfigureAwait(false);
        }
        catch (WgApiException ex) when (ex.Kind == WgErrorKind.Transient)
        {
            _log.LogWarning("Name lookup failed ({Error}); using cached IDs where available", ex.Message);
            foreach (var n in missing)
                if (cached.TryGetValue(n, out var c) && c.AccountId is long old) result[n] = old;
            return (result, true);
        }
        foreach (var n in missing)
        {
            if (found.TryGetValue(n, out var e))
            {
                result[n] = e.AccountId;
                _accounts.Put(region, n, e.AccountId, e.Nickname);
            }
            else
            {
                _accounts.Put(region, n, null, n);
            }
        }
        return (result, false);
    }

    /// <param name="Unavailable">The API could not be reached and nothing was cached: unknown, not "no data".</param>
    private sealed record AccountEntry(AccountInfoDto Dto, DateTimeOffset FetchedAt, bool Stale = false, bool Unavailable = false);

    /// <param name="forced">The accounts asked for whatever the cache holds (a refresh, the local player).</param>
    private async Task<Dictionary<long, AccountEntry?>> GetAccountInfosAsync(
        Region region, List<long> ids, RequestPriority priority, HashSet<long> forced, CancellationToken ct)
    {
        var maxAge = TimeSpan.FromMinutes(_settings().PlayerCacheMinutes);
        var result = new Dictionary<long, AccountEntry?>();
        var missing = new List<long>();
        var stale = new Dictionary<long, CachedJson>();
        foreach (var id in ids)
        {
            var c = _cache.Get(region, KindAccount, Key(id));
            if (IsFresh(c, maxAge, forced.Contains(id)))
                result[id] = c.Json is null ? null : new AccountEntry(Deserialize<AccountInfoDto>(c.Json), c.FetchedAt);
            else
            {
                missing.Add(id);
                if (c?.Json is not null) stale[id] = c;
            }
        }

        if (missing.Count > 0)
        {
            Dictionary<long, JsonElement?> raw;
            try
            {
                raw = await _api.GetAccountInfoRawAsync(region, missing, priority, ct, extra: WgApiClient.ModeAccountExtra).ConfigureAwait(false);
            }
            catch (WgApiException ex) when (ex.Kind == WgErrorKind.Transient && stale.Count > 0)
            {
                _log.LogWarning("account/info failed ({Error}); showing {Count} cached profiles", ex.Message, stale.Count);
                foreach (var id in missing)
                    result[id] = stale.TryGetValue(id, out var c) ? new AccountEntry(Deserialize<AccountInfoDto>(c.Json!), c.FetchedAt, true)
                        : new AccountEntry(new AccountInfoDto(), DateTimeOffset.UtcNow, Unavailable: true);
                return result;
            }
            var now = DateTimeOffset.UtcNow;
            foreach (var id in missing)
                result[id] = Store(region, KindAccount, id, raw) is { } json ? new AccountEntry(Deserialize<AccountInfoDto>(json), now) : null;
        }
        return result;
    }

    /// <summary>A player's clan: its tag and, for the league lookup, its ID (0 when the API did not give one).</summary>
    private sealed record ClanRef(string Tag, long ClanId);

    private async Task<Dictionary<long, ClanRef?>> LoadClansAsync(Region region, List<long> ids, RequestPriority priority, CancellationToken ct)
    {
        var maxAge = TimeSpan.FromHours(_settings().ClanCacheHours);
        var result = new Dictionary<long, ClanRef?>();
        var missing = new List<long>();
        foreach (var id in ids)
        {
            var c = _cache.Get(region, KindClan, Key(id));
            if (c is not null && c.Age < maxAge) result[id] = Clan(c.Json);
            else missing.Add(id);
        }

        if (missing.Count > 0)
        {
            Dictionary<long, JsonElement?> raw;
            try
            {
                raw = await _api.GetClanInfoRawAsync(region, missing, priority, ct).ConfigureAwait(false);
            }
            catch (WgApiException ex) when (ex.Kind == WgErrorKind.Transient)
            {
                foreach (var id in missing) result[id] = Clan(_cache.Get(region, KindClan, Key(id))?.Json);
                _log.LogInformation("Clan lookup failed ({Error}); using cached tags", ex.Message);
                return result;
            }
            foreach (var id in missing) result[id] = Clan(Store(region, KindClan, id, raw));
        }
        return result;

        static ClanRef? Clan(string? json)
        {
            if (json is null) return null;
            var dto = Deserialize<ClanAccountInfoDto>(json);
            return dto.Clan?.Tag is { Length: > 0 } tag ? new ClanRef(tag, dto.ClanId ?? dto.Clan.ClanId) : null;
        }
    }

    private async Task<(List<ShipStatsDto> Ships, bool Stale)> GetShipStatsAsync(
        Region region, long id, RequestPriority priority, bool force, CancellationToken ct)
    {
        var maxAge = TimeSpan.FromMinutes(_settings().PlayerCacheMinutes);
        var c = _cache.Get(region, KindShips, Key(id));
        string? json;
        var stale = false;
        if (IsFresh(c, maxAge, force))
        {
            json = c.Json;
        }
        else
        {
            try
            {
                var el = await _api.GetShipStatsRawAsync(region, id, priority, ct).ConfigureAwait(false);
                json = el?.GetRawText();
                _cache.Put(region, KindShips, Key(id), json);
            }
            catch (WgApiException ex) when (ex.Kind == WgErrorKind.Transient && c?.Json is not null)
            {
                _log.LogInformation("ships/stats failed for {Id} ({Error}); using cached copy", id, ex.Message);
                json = c.Json;
                stale = true;
            }
        }
        return (json is null ? [] : Deserialize<List<ShipStatsDto>>(json), stale);
    }

    /// <summary>
    /// A cached statistics response that is used as it is: not too old, with every game mode in it, and no forced
    /// refresh. One that is not fresh is still what is shown when the API cannot be reached.
    /// </summary>
    private static bool IsFresh([System.Diagnostics.CodeAnalysis.NotNullWhen(true)] CachedJson? c, TimeSpan maxAge, bool force) =>
        !force && c is not null && c.Age < maxAge && HasModeData(c.Json);

    /// <summary>Puts one account's part of a fetched answer into the cache (null = the API has nothing for it) and returns it.</summary>
    private string? Store(Region region, string kind, long id, Dictionary<long, JsonElement?> raw)
    {
        raw.TryGetValue(id, out var el);
        var json = el?.GetRawText();
        _cache.Put(region, kind, Key(id), json);
        return json;
    }

    /// <summary>
    /// False for a cached response from before Foretop loaded the other game modes (it has no co-op block): it is then
    /// fetched again like an expired one, but still used when the API cannot be reached. Null (no data) needs nothing.
    /// </summary>
    internal static bool HasModeData(string? json) => json is null || json == "[]"
        || json.Contains("\"pve\"", StringComparison.Ordinal)
        || json.Contains("\"hidden_profile\":true", StringComparison.Ordinal); // hidden: no statistics in any mode

    /// <summary>Activity since the newest snapshot at least 7 (and 28) days old.</summary>
    internal static (RecentStats? R7, RecentStats? R28) RecentFromSnapshots(List<PlayerSnapshot> snaps, StatTotals overall)
    {
        var now = DateTimeOffset.UtcNow;
        var valid = snaps.Where(s => s.Totals.Battles <= overall.Battles).ToList();
        var b7 = valid.LastOrDefault(s => s.TakenAt <= now.AddDays(-7));
        var b28 = valid.LastOrDefault(s => s.TakenAt <= now.AddDays(-28)) ?? valid.FirstOrDefault(s => s.TakenAt <= now.AddDays(-8));
        // A baseline far older than the column's span would show months of activity under "7 days" or "28 days":
        // then there is no such value (shown as "—"), not a misleading one.
        if (b7 is not null && b7.TakenAt < now.AddDays(-14)) b7 = null;
        if (b28 is not null && b28.TakenAt < now.AddDays(-56)) b28 = null;
        return (Make(b7), Make(b28));

        RecentStats? Make(PlayerSnapshot? s) =>
            s is null ? null : new RecentStats(overall.Minus(s.Totals), s.TakenAt);
    }

    // ------------------------------------------------------------------ helpers

    private static string Key(long id) => id.ToString(CultureInfo.InvariantCulture);

    private static T Deserialize<T>(string json) => JsonSerializer.Deserialize<T>(json, WgJson.Options)!;

    private static DateTimeOffset? FromUnix(long t) => t > 0 ? DateTimeOffset.FromUnixTimeSeconds(t) : null;
}
