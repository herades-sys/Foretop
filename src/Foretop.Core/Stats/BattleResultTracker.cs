using System.Text.Json;
using Foretop.Core.Api;
using Foretop.Core.Data;
using Foretop.Core.Game;
using Foretop.Core.Settings;
using Microsoft.Extensions.Logging;
using ShipTotals = System.Collections.Generic.Dictionary<(string Mode, long ShipId), Foretop.Core.Personal.ShipCombatTotals>;

namespace Foretop.Core.Stats;

/// <summary>
/// Your own result in each battle, from the official API: the account's totals for the battle's mode are read when the
/// battle starts, and again after it ends until the API has counted it; the difference is that battle's damage, win,
/// base XP, frags and survival. Only Random, Ranked and Co-op battles have such totals. Nothing is estimated: a battle the
/// API does not count stays without values.
/// </summary>
public sealed class BattleResultTracker
{
    private static readonly TimeSpan[] PollDelays =
    [
        TimeSpan.FromSeconds(20), TimeSpan.FromSeconds(40), TimeSpan.FromSeconds(60), TimeSpan.FromSeconds(90),
    ];
    private static readonly TimeSpan PollEvery = TimeSpan.FromMinutes(2);
    /// <summary>A battle you leave early is counted when it ends on the server, up to 20 minutes later.</summary>
    private static readonly TimeSpan PollFor = TimeSpan.FromMinutes(30);
    private static readonly TimeSpan GiveUpAfter = TimeSpan.FromDays(1);
    /// <summary>
    /// A battle whose totals could not be read at its start gets them read later, but only this long after the start:
    /// no Random, Ranked or Co-op battle runs longer, and a roster file left behind by a closed game must not keep
    /// Foretop asking.
    /// </summary>
    private static readonly TimeSpan LateBaselineFor = TimeSpan.FromMinutes(20);

    private readonly WgApiClient _api;
    private readonly AccountStore _accounts;
    private readonly BattleResultStore _store;
    private readonly SnapshotStore _snapshots;
    private readonly Func<AppSettings> _settings;
    private readonly ILogger _log;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private string? _currentKey;
    /// <summary>The battle whose totals at the start are being read right now, so that only one task does that.</summary>
    private string? _recordingStartOf;
    /// <summary>Goes up whenever fetched totals changed a stored row (under the lock); read without it.</summary>
    private int _applied;
    private CancellationTokenSource? _poll;

    public BattleResultTracker(WgApiClient api, AccountStore accounts, BattleResultStore store, SnapshotStore snapshots,
        Func<AppSettings> settings, ILogger<BattleResultTracker> log)
    {
        _api = api;
        _accounts = accounts;
        _store = store;
        _snapshots = snapshots;
        _settings = settings;
        _log = log;
    }

    /// <summary>A result row was added or changed.</summary>
    public event Action? Changed;

    /// <summary>Name, tier and class of a ship (kept with each battle so later rebalances do not change history).</summary>
    public Func<long, (string Name, int Tier, string Class)?>? ShipLookup { get; set; }

    /// <summary>Expected values for the battle rating (wows-numbers); optional.</summary>
    public Func<CancellationToken, Task<IReadOnlyDictionary<long, ExpectedValues>>>? Expected { get; set; }

    public BattleResultStore Store => _store;

    /// <summary>The lock is taken (tests: no API call may run while it is).</summary>
    internal bool IsLocked => _gate.CurrentCount == 0;

    /// <summary>Wait between the tries to read the totals when a battle starts (tests shorten it).</summary>
    internal TimeSpan StartRetryDelay { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>How often the totals are asked for again while the API cannot be reached and the battle runs (tests shorten it).</summary>
    internal TimeSpan LateBaselineEvery { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>Hook to the watcher. Call once.</summary>
    public void Attach(BattleWatcher watcher)
    {
        watcher.BattleStarted += info => _ = Task.Run(() => OnBattleStartedAsync(info));
        watcher.BattleEnded += () => _ = Task.Run(OnBattleEndedAsync);
    }

    /// <summary>At start-up: expires old open rows and checks the rest once (results may have come in while closed).</summary>
    public async Task ResumeAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_store.AllOpen().Count == 0) return;
            var now = DateTimeOffset.UtcNow;
            ExpireOld(now);
            // Rows still open here are battles from before this start; a battle still running is re-detected by the watcher
            // and then gets its end time again (one the watcher has already found again is left alone).
            _store.UpsertMany(_store.AllOpen().Where(r => r.EndedAt is null && r.BattleKey != _currentKey).Select(r => Ended(r, now)).ToList());
        }
        finally
        {
            _gate.Release();
        }
        Changed?.Invoke();
        if (_store.AllOpen().Count > 0) StartPolling();
    }

    /// <summary>
    /// A battle the API has not counted within a day will not be counted any more. Done at start-up, at every round of
    /// the poll and when a battle starts: left open while Foretop runs for days, such a battle could take the result of
    /// a later one. Call under the lock.
    /// </summary>
    private bool ExpireOld(DateTimeOffset now)
    {
        var old = _store.AllOpen().Where(r => now - r.StartedAt > GiveUpAfter)
            .Select(r => r with { Status = ResultStatus.Expired, ResolvedAt = now }).ToList();
        _store.UpsertMany(old);
        return old.Count > 0;
    }

    /// <summary>
    /// The row of a battle that is over. One still waiting for its totals at the start (the API was unreachable for the
    /// whole battle) has nothing to measure from: totals read from now on may already count it, so it has no result.
    /// </summary>
    private static BattleResult Ended(BattleResult r, DateTimeOffset now) => r is { IsOpen: true, Baseline: null }
        ? WithoutTotals(r, ResultMath.NoStartTotalsNote) with { EndedAt = now }
        : r with { EndedAt = now };

    /// <summary>
    /// The row as a battle without a result. A battle of a type the API keeps totals for says why it has none
    /// (<paramref name="why"/>); one of another type needs no reason and gets none.
    /// </summary>
    private static BattleResult WithoutTotals(BattleResult r, string? why) => r with
    {
        Status = ResultStatus.Unavailable,
        Extras = why is not null && ResultModes.HasTotals(r.Mode)
            ? (r.Extras ?? new Personal.PersonalExtras()) with { ResultNote = why }
            : r.Extras,
    };

    internal async Task OnBattleStartedAsync(ArenaInfo info)
    {
        try
        {
            bool record;
            await _gate.WaitAsync().ConfigureAwait(false);
            try
            {
                record = NoteBattleStarted(info);
            }
            finally
            {
                _gate.Release();
            }
            Changed?.Invoke();
            if (!record) return;
            try
            {
                await RecordStartAsync(info).ConfigureAwait(false);
            }
            finally
            {
                Interlocked.CompareExchange(ref _recordingStartOf, null, info.BattleKey);
            }
        }
        catch (Exception ex)
        {
            _log.LogWarning("Battle result: start of {Key} not recorded: {Error}", info.BattleKey, ex.Message);
        }
    }

    /// <summary>What a starting battle changes at once, under the lock (no API call).</summary>
    /// <returns>True when the battle's totals at its start are still to be read (<see cref="RecordStartAsync"/>).</returns>
    private bool NoteBattleStarted(ArenaInfo info)
    {
        var now = DateTimeOffset.UtcNow;
        // A new battle while the previous one is still open means its end was missed (the deletion of
        // tempArenaInfo.json went unseen): it has ended now. Left open, it would hold back every later result.
        if (_currentKey is { } previous && previous != info.BattleKey && _store.Get(previous) is { EndedAt: null, IsOpen: true } open)
            _store.Upsert(Ended(open, now));
        _currentKey = info.BattleKey;
        ExpireOld(now);
        if (info.Self is null || string.IsNullOrWhiteSpace(info.PlayerName))
        {
            _log.LogInformation("Battle result: {Key} not tracked (no own ship or player name in the roster)", info.BattleKey);
            return false;
        }

        if (_store.Get(info.BattleKey) is { } existing)
        {
            // Same battle seen again (Foretop restarted mid-battle): keep the baseline taken at its start.
            if (existing.EndedAt is not null && existing.IsOpen) _store.Upsert(existing with { EndedAt = null });
            // Only a battle still waiting for that baseline has something left to read.
            if (existing is not { IsOpen: true, Baseline: null }) return false;
        }

        if (_recordingStartOf == info.BattleKey) return false; // the task that saw this battle first is still at it
        _recordingStartOf = info.BattleKey;
        return true;
    }

    /// <summary>
    /// Reads the account's totals at the start of a battle and stores the battle with them. The API calls run without
    /// the lock: with the API slow or down they take a minute or more, and the end of the battle and the checks of
    /// earlier battles must not wait for them. While the API cannot be reached the battle is stored as waiting, without
    /// totals, and they are asked for again for as long as it runs: totals read during a battle are as good as those
    /// read at its start. Once it is over they are not (it may already be counted), and it stays without a result.
    /// </summary>
    private async Task RecordStartAsync(ArenaInfo info)
    {
        var key = info.BattleKey;
        var self = info.Self!;
        var region = _settings().Region;
        var started = info.StartedAt is { } s ? new DateTimeOffset(s) : DateTimeOffset.UtcNow;
        var mode = ResultModes.FromMatchGroup(info.MatchGroup);
        var accountId = await ResolveAccountAsync(region, info.PlayerName!).ConfigureAwait(false);
        if (accountId is null)
        {
            _log.LogWarning("Battle result: account {Name} not found on {Region}", info.PlayerName, region);
            return;
        }

        var ship = ShipLookup?.Invoke(self.ShipId);
        var extras = mode is null ? null : new Personal.PersonalExtras
        {
            Map = info.MapName,
            MatchGroup = info.MatchGroup,
            ShipName = ship?.Name,
            ShipTier = ship?.Tier,
            ShipClass = ship?.Class,
        };
        var fresh = new BattleResult(key, region, accountId.Value, mode ?? info.MatchGroup, self.ShipId, started, null,
            ResultStatus.Pending, null, null, null, extras);
        // Counted from the start of the battle, or from now should the roster file carry a time that lies ahead.
        var seen = DateTimeOffset.UtcNow;
        var retryUntil = (started < seen ? started : seen) + LateBaselineFor;

        for (var round = 0; ; round++)
        {
            // Everything that needs the API first, without the lock. A battle type without totals needs none of it.
            var applied = Volatile.Read(ref _applied);
            (AccountStatisticsDto? Stats, bool Unreachable, bool Hidden) fetched = mode is null
                ? (null, false, false)
                : await FetchAsync(region, accountId.Value, retries: round == 0 ? 3 : 0).ConfigureAwait(false);
            var stats = fetched.Stats;
            var ships = stats is null ? new ShipTotals() : await FetchOverlapShipsAsync(region, accountId.Value, stats).ConfigureAwait(false);
            var baseline = mode is null ? null : ResultModes.Pick(stats, mode);
            var shipBaseline = baseline is null ? null : await FetchShipAsync(region, accountId.Value, self.ShipId, mode!).ConfigureAwait(false);

            var later = new List<BattleResult>();
            bool again;
            await _gate.WaitAsync().ConfigureAwait(false);
            try
            {
                var whyNone = fetched.Hidden ? ResultMath.HiddenProfileNote : fetched.Unreachable ? ResultMath.NoStartTotalsNote : null;
                again = StoreStart(fresh, stats, fetched.Unreachable && DateTimeOffset.UtcNow < retryUntil, baseline, shipBaseline, ships, applied, later, whyNone);
            }
            finally
            {
                _gate.Release();
            }
            if (!again || round == 0) Changed?.Invoke(); // later rounds that only wait have stored nothing new
            await CompleteLaterAsync(later).ConfigureAwait(false);
            if (!again) return;
            // Unreachable: wait before asking again. Totals overtaken by a check meanwhile: ask again at once.
            if (fetched.Unreachable) await Task.Delay(LateBaselineEvery).ConfigureAwait(false);
        }
    }

    /// <summary>Stores a starting battle with what <see cref="RecordStartAsync"/> has read. Call under the lock.</summary>
    /// <param name="fresh">The battle as a new row: waiting, without totals.</param>
    /// <param name="askAgain">The API could not be reached and it is not too late to ask again.</param>
    /// <param name="applied">The value of the change counter from before the totals were fetched.</param>
    /// <param name="later">Receives earlier battles counted by these totals, still to be completed (outside the lock).</param>
    /// <param name="whyNone">Why there are no totals, when that is known (hidden profile, API not reachable).</param>
    /// <returns>True when the totals have to be read again.</returns>
    private bool StoreStart(BattleResult fresh, AccountStatisticsDto? stats, bool askAgain, StatTotals? baseline,
        Personal.ShipCombatTotals? shipBaseline, ShipTotals ships, int applied, List<BattleResult> later, string? whyNone = null)
    {
        var stored = _store.Get(fresh.BattleKey);
        if (stored is not null and not { IsOpen: true, Baseline: null }) return false; // ended or given up meanwhile
        var row = stored ?? fresh;

        if (_currentKey != fresh.BattleKey)
        {
            // The battle ended while its totals were being read: they may already count it.
            _store.Upsert(Ended(row, DateTimeOffset.UtcNow));
            _log.LogInformation("Battle result: {Key} was over before its totals at the start were read", row.BattleKey);
            return false;
        }

        if (askAgain)
        {
            if (stored is null) _store.Upsert(row); // shown as running; the totals follow
            return true;
        }

        if (stats is not null)
        {
            // A check that ran meanwhile applied totals of its own, possibly newer ones: a baseline from these could
            // then lack a battle that is already counted. Read them again.
            if (Volatile.Read(ref _applied) != applied) return true;
            ApplyTotals(row.Region, row.AccountId, stats, later, ships);
        }

        // No totals: the battle type has none, the profile is hidden, or the API stayed unreachable. The row says which.
        _store.Upsert(baseline is null
            ? WithoutTotals(row, whyNone)
            : row with
            {
                Status = ResultStatus.Pending,
                Baseline = baseline,
                Extras = row.Extras is { } x ? x with { ShipBaseline = shipBaseline } : null,
            });
        _log.LogInformation("Battle result: {Key} ({Mode}) baseline {Battles} battles", row.BattleKey, row.Mode, baseline?.Battles);
        return false;
    }

    internal async Task OnBattleEndedAsync()
    {
        try
        {
            await _gate.WaitAsync().ConfigureAwait(false);
            try
            {
                if (_currentKey is { } key && _store.Get(key) is { EndedAt: null } r)
                    _store.Upsert(Ended(r, DateTimeOffset.UtcNow));
                _currentKey = null;
            }
            finally
            {
                _gate.Release();
            }
            Changed?.Invoke();
            StartPolling();
        }
        catch (Exception ex)
        {
            _log.LogWarning("Battle result: end not recorded: {Error}", ex.Message);
        }
    }

    private void StartPolling()
    {
        var cts = new CancellationTokenSource();
        Interlocked.Exchange(ref _poll, cts)?.Cancel();
        _ = Task.Run(() => PollAsync(cts.Token));
    }

    private async Task PollAsync(CancellationToken ct)
    {
        var until = DateTimeOffset.UtcNow + PollFor;
        for (var i = 0; DateTimeOffset.UtcNow < until; i++)
        {
            try
            {
                await Task.Delay(i < PollDelays.Length ? PollDelays[i] : PollEvery, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            try
            {
                if (!await PollOnceAsync(ct).ConfigureAwait(false)) return;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                _log.LogWarning(ex, "Battle result: checking open battles failed; trying again at the next interval");
            }
        }
    }

    /// <summary>
    /// One round of the poll: first gives up on battles not counted within a day (they take no part in what follows),
    /// then checks the rest. False when nothing is left to wait for.
    /// </summary>
    internal async Task<bool> PollOnceAsync(CancellationToken ct)
    {
        bool expired;
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            expired = ExpireOld(DateTimeOffset.UtcNow);
        }
        finally
        {
            _gate.Release();
        }
        if (expired) Changed?.Invoke();
        return await CheckOpenAsync(ct).ConfigureAwait(false);
    }

    /// <summary>Fetches totals for every account with open battles that have ended. False when nothing is left to wait for.</summary>
    internal async Task<bool> CheckOpenAsync(CancellationToken ct)
    {
        // No API call runs under the lock: with the API slow or down they can take a minute, and a battle starting
        // meanwhile must not wait for them to record its baseline. The account totals are fetched first; the lock only
        // covers reading the open rows again and applying the totals; counted battles are completed afterwards.
        var waiting = _store.AllOpen().Where(r => r.EndedAt is not null).Select(r => (r.Region, r.AccountId)).Distinct().ToList();
        if (waiting.Count == 0) return false;
        var fetched = new List<(Region Region, long AccountId, AccountStatisticsDto Stats, ShipTotals Ships)>();
        foreach (var (region, account) in waiting)
            if ((await FetchAsync(region, account, retries: 0).ConfigureAwait(false)).Stats is { } stats)
                fetched.Add((region, account, stats, await FetchOverlapShipsAsync(region, account, stats).ConfigureAwait(false)));

        await _gate.WaitAsync(ct).ConfigureAwait(false);
        var changed = false;
        var later = new List<BattleResult>();
        bool stillOpen;
        try
        {
            foreach (var (region, account, stats, ships) in fetched)
                changed |= ApplyTotals(region, account, stats, later, ships);
            stillOpen = _store.AllOpen().Any(r => r.EndedAt is not null);
        }
        finally
        {
            _gate.Release();
            // Only when a result changed: every listener reloads (Dashboard, My performance, replay enrichment).
            if (changed) Changed?.Invoke();
        }
        await CompleteLaterAsync(later).ConfigureAwait(false);
        return stillOpen;
    }

    /// <summary>Runs <see cref="ResultMath.Apply"/> for each mode with open battles of this account. Call under the lock.</summary>
    /// <param name="later">Receives the battles counted now that still need the API (ship difference, battle rating).</param>
    /// <param name="ships">Current ship totals for telling overlapping battles apart (<see cref="FetchOverlapShipsAsync"/>).</param>
    /// <returns>True when a battle's status changed (counted, combined, merged…).</returns>
    private bool ApplyTotals(Region region, long accountId, AccountStatisticsDto stats, List<BattleResult> later, ShipTotals ships)
    {
        if (StatTotals.From(stats.Pvp) is { } pvp) _snapshots.AddIfChanged(region, accountId, pvp);
        var now = DateTimeOffset.UtcNow;
        var changed = false;
        var rows = new List<BattleResult>();
        foreach (var mode in _store.Open(region, accountId).GroupBy(r => r.Mode))
        {
            if (ResultModes.Pick(stats, mode.Key) is not { } totals) continue;
            var before = mode.GroupBy(x => x.BattleKey).ToDictionary(g => g.Key, g => g.First().Status);
            int? ShipGain(BattleResult row) =>
                row.Extras?.ShipBaseline is { } atStart && ships.TryGetValue((row.Mode, row.ShipId), out var current)
                    ? current.Battles - atStart.Battles : null;
            foreach (var applied in ResultMath.Apply(mode.ToList(), totals, now, ShipGain))
            {
                if (!before.TryGetValue(applied.BattleKey, out var was) || was != applied.Status) changed = true;
                var r = applied;
                if (applied.Status is ResultStatus.Ok or ResultStatus.Combined && applied.ResolvedAt == now)
                {
                    if (applied.Status == ResultStatus.Combined)
                    {
                        var x = applied.Extras ?? new Personal.PersonalExtras();
                        r = applied with { Extras = x with { ShipDeltaNote = "several battles were counted at once", ShipBaseline = null } };
                    }
                    else if (NeedsCompletion(applied)) later.Add(applied);
                }
                rows.Add(r);
                if (r.Status is ResultStatus.Ok or ResultStatus.Combined)
                    _log.LogInformation("Battle result: {Key} {Status}: {Battles} battle(s), {Damage} damage, {Wins} win(s)",
                        r.BattleKey, r.Status, r.Result!.Battles, r.Result.Damage, r.Result.Wins);
            }
        }
        _store.UpsertMany(rows); // the counted, merged and re-based rows together, or none
        if (rows.Count > 0) Interlocked.Increment(ref _applied);
        return changed;
    }

    private bool NeedsCompletion(BattleResult r) =>
        r.Extras is { ShipBaseline: not null, ShipDelta: null }
        || (r.Result is { Battles: 1 } && Expected is not null && PersonalRating.AppliesTo(r.Mode));

    /// <summary>
    /// Ship totals by (mode, ship). Only fetched when one battle was counted while several ended battles of that mode
    /// are open: then the ship that gained a battle tells which of them it was (<see cref="ResultMath.Apply"/>). Empty
    /// otherwise, which is nearly always. Calls the API.
    /// </summary>
    private async Task<ShipTotals> FetchOverlapShipsAsync(Region region, long accountId, AccountStatisticsDto stats)
    {
        var ships = new ShipTotals();
        foreach (var mode in _store.Open(region, accountId).GroupBy(r => r.Mode))
        {
            if (ResultModes.Pick(stats, mode.Key) is not { } totals) continue;
            if (ResultMath.Overlapping(mode.ToList(), totals) is not { } ended) continue;
            _log.LogInformation("Battle result: one battle counted with {Count} open ({Mode}); asking which ship gained it", ended.Count, mode.Key);
            foreach (var shipId in ended.Select(r => r.ShipId).Distinct())
                if (await FetchShipAsync(region, accountId, shipId, mode.Key).ConfigureAwait(false) is { } t)
                    ships[(mode.Key, shipId)] = t;
        }
        return ships;
    }

    /// <summary>
    /// Completes battles counted under the lock with what needs the API, without holding the lock: the calls can be
    /// slow, and a battle starting meanwhile records its baseline at once. The extras are then written onto the row
    /// only if it is still as it was counted (a later check may have merged or re-based it in between).
    /// </summary>
    private async Task CompleteLaterAsync(List<BattleResult> rows)
    {
        if (rows.Count == 0) return;
        var done = new List<BattleResult>();
        foreach (var r in rows) done.Add(await CompleteAsync(r).ConfigureAwait(false));

        await _gate.WaitAsync().ConfigureAwait(false);
        var saved = new List<BattleResult>();
        try
        {
            foreach (var d in done)
                if (_store.Get(d.BattleKey) is { } cur && cur.Status == d.Status && cur.Result == d.Result
                    && cur.ResolvedAt?.ToUnixTimeSeconds() == d.ResolvedAt?.ToUnixTimeSeconds())
                    saved.Add(cur with { Extras = d.Extras });
            if (saved.Count > 0) _store.UpsertMany(saved);
        }
        finally
        {
            _gate.Release();
        }
        if (saved.Count > 0) Changed?.Invoke();
    }

    /// <summary>
    /// When a battle is counted: the played ship's combat difference (exactly one battle more on that ship, else not
    /// used) and the battle rating from the expected values of that moment. Both are kept with the row. Calls the API:
    /// never under the lock.
    /// </summary>
    private async Task<BattleResult> CompleteAsync(BattleResult r)
    {
        var x = r.Extras ?? new Personal.PersonalExtras();
        if (x.ShipBaseline is { } before && x.ShipDelta is null)
        {
            var after = await FetchShipAsync(r.Region, r.AccountId, r.ShipId, r.Mode).ConfigureAwait(false);
            var delta = after?.Minus(before);
            x = delta switch
            {
                { Battles: 1 } => x with { ShipDelta = delta },
                null => x with { ShipDeltaNote = "ship statistics could not be fetched" },
                _ => x with { ShipDeltaNote = $"the ship's totals changed by {delta.Battles} battles" },
            };
        }
        if (r.Result is { Battles: 1 } one && Expected is not null && PersonalRating.AppliesTo(r.Mode))
        {
            try
            {
                var expected = await Expected(CancellationToken.None).ConfigureAwait(false);
                if (PersonalRating.OfBattle(r.ShipId, one, expected) is var (rating, against))
                    x = x with { Rating = rating, RatingExpected = against };
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
            {
                _log.LogInformation("Battle rating not calculated: {Error}", ex.Message);
            }
        }
        return r with { Extras = x };
    }

    /// <summary>The played ship's combat totals in the battle's mode; null when hidden, unreachable or never played.</summary>
    private async Task<Personal.ShipCombatTotals?> FetchShipAsync(Region region, long accountId, long shipId, string mode)
    {
        try
        {
            var raw = await _api.GetShipCombatRawAsync(region, accountId, shipId, mode, RequestPriority.High, CancellationToken.None)
                .ConfigureAwait(false);
            return raw is { } j ? Personal.ShipCombatTotals.From(j, mode) : null;
        }
        catch (Exception ex) when (ex is WgApiException or HttpRequestException or TaskCanceledException or JsonException)
        {
            _log.LogInformation("Ship combat totals not fetched: {Error}", ex.Message);
            return null;
        }
    }

    private async Task<long?> ResolveAccountAsync(Region region, string name)
    {
        if (_accounts.Get(region, [name]).TryGetValue(name, out var cached) && cached.AccountId is { } id) return id;
        var found = await _api.ResolveNicknamesAsync(region, [name], RequestPriority.High, CancellationToken.None).ConfigureAwait(false);
        if (!found.TryGetValue(name, out var e)) return null;
        _accounts.Put(region, name, e.AccountId, e.Nickname);
        return e.AccountId;
    }

    /// <summary>
    /// Fresh account totals (never from the cache). Without totals, Unreachable tells the two reasons apart: false when
    /// the profile is hidden or the account has no data (asking again will not help), true when the API could not be
    /// reached or its answer not read (asking again later may). Hidden is the first of these, for the text of the row.
    /// </summary>
    private async Task<(AccountStatisticsDto? Stats, bool Unreachable, bool Hidden)> FetchAsync(Region region, long accountId, int retries)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                var raw = await _api.GetAccountInfoRawAsync(region, [accountId], RequestPriority.High, CancellationToken.None,
                    extra: WgApiClient.ResultAccountExtra).ConfigureAwait(false);
                if (!raw.TryGetValue(accountId, out var json) || json is null) return (null, false, false);
                var dto = json.Value.Deserialize<AccountInfoDto>(WgJson.Options);
                if (dto is { HiddenProfile: true }) _log.LogInformation("Battle result: no account totals, the profile is hidden");
                return (dto is null || dto.HiddenProfile ? null : dto.Statistics, false, dto is { HiddenProfile: true });
            }
            catch (Exception ex) when (ex is WgApiException or HttpRequestException or TaskCanceledException or JsonException)
            {
                if (attempt >= retries)
                {
                    _log.LogWarning("Battle result: account totals not fetched: {Error}", ex.Message);
                    return (null, true, false);
                }
                await Task.Delay(StartRetryDelay).ConfigureAwait(false);
            }
        }
    }
}
