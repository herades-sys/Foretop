using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using Foretop.Core.Api;
using Foretop.Core.Data;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Foretop.Core.Clans;

/// <summary>The leagues of Clan Battles, best first. The numbers are Wargaming's.</summary>
public enum ClanLeague
{
    Hurricane = 0,
    Typhoon = 1,
    Storm = 2,
    Gale = 3,
    Squall = 4,
}

public static class ClanLeagues
{
    /// <summary>"Typhoon League", as the game names it.</summary>
    public static string Label(ClanLeague league) => league + " League";

    /// <summary>
    /// The league a clan-tag colour of the game stands for; null for the grey of a clan that has not played Clan
    /// Battles and for a colour Foretop does not know. The colour is what Wargaming's clan site reports per clan, and
    /// it is the only field there that matches the game between two seasons: the league number is then already that of
    /// the season to come (everybody in Squall), while the tag keeps the colour of the league the clan reached.
    /// </summary>
    public static ClanLeague? FromColour(string? hex) => hex?.Trim().ToLowerInvariant() switch
    {
        "#cda4ff" => ClanLeague.Hurricane,
        "#bee7bd" => ClanLeague.Typhoon,
        "#e3d6a0" => ClanLeague.Storm,
        "#cce4e4" => ClanLeague.Gale,
        "#cc9966" => ClanLeague.Squall,
        _ => null,
    };

    /// <summary>The colour of a clan without Clan Battles; any other colour that is not a league's is news.</summary>
    internal const string NoLeagueColour = "#b3b3b3";
}

/// <summary>
/// Reads the Clan Battles league of clans from Wargaming's clan site (clans.worldofwarships.eu, .com, .asia), one
/// request per clan, and caches it per clan. The documented Wargaming API has no league; this interface of the clan
/// site is not documented and may change, so nothing here is allowed to fail a battle: network and format problems are
/// logged, cached leagues are used where there are some, and the rest of the clans stay without a league. Only clan
/// IDs are sent: no application ID and no account IDs.
/// </summary>
public sealed class ClanLeagueClient(HttpClient http, ApiCache cache, ILogger<ClanLeagueClient>? log = null)
{
    private const string Kind = "clan_league";
    private const int ParallelRequests = 4;
    private readonly ILogger _log = (ILogger?)log ?? NullLogger.Instance;

    /// <summary>How long a league is reused before asking again. A league changes at most once in an evening of Clan Battles.</summary>
    public static readonly TimeSpan MaxAge = TimeSpan.FromHours(12);

    /// <summary>The region's clan site.</summary>
    public static string Host(Region r) => r switch
    {
        Region.Eu => "https://clans.worldofwarships.eu",
        Region.Na => "https://clans.worldofwarships.com",
        Region.Asia => "https://clans.worldofwarships.asia",
        _ => throw new ArgumentOutOfRangeException(nameof(r)),
    };

    /// <summary>The league of every clan that is in one; clans without Clan Battles are not in the answer.</summary>
    public async Task<IReadOnlyDictionary<long, ClanLeague>> GetAsync(Region region, IReadOnlyCollection<long> clanIds, CancellationToken ct)
    {
        var result = new Dictionary<long, ClanLeague>();
        var missing = new List<long>();
        var stale = new Dictionary<long, ClanLeague>();
        foreach (var id in clanIds.Where(id => id > 0).Distinct())
        {
            var c = cache.Get(region, Kind, Key(id));
            var value = c is null ? null : FromCache(c.Json);
            if (c is not null && c.Age < MaxAge)
            {
                if (value is { } league) result[id] = league;
                continue; // fresh, also for a clan without a league
            }
            missing.Add(id);
            if (value is { } old) stale[id] = old;
        }
        if (missing.Count == 0) return result;

        // The first request that cannot reach the site ends the asking: the others would only fail the same way.
        string? down = null;
        using var gate = new SemaphoreSlim(ParallelRequests);
        var answers = await Task.WhenAll(missing.Select(async id =>
        {
            await gate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                if (Volatile.Read(ref down) is not null) return (Id: id, Known: false, League: (ClanLeague?)null);
                var league = await FetchAsync(region, id, ct).ConfigureAwait(false);
                return (Id: id, Known: true, League: league);
            }
            catch (Exception ex) when (ex is HttpRequestException or JsonException or NotSupportedException
                                           || ex is TaskCanceledException && !ct.IsCancellationRequested)
            {
                // An answer of an unexpected form concerns this clan only; anything else is the site or the network.
                if (ex is not JsonException) Interlocked.CompareExchange(ref down, ex.Message, null);
                else _log.LogWarning("Clan site: unexpected answer for clan {ClanId} ({Message})", id, ex.Message);
                return (Id: id, Known: false, League: (ClanLeague?)null);
            }
            finally
            {
                gate.Release();
            }
        })).ConfigureAwait(false);

        foreach (var (id, known, league) in answers)
        {
            if (known)
            {
                cache.Put(region, Kind, Key(id), league is { } l ? ToCache(l) : null); // no league: remembered, asked again after MaxAge
                if (league is { } fresh) result[id] = fresh;
            }
            else if (stale.TryGetValue(id, out var old))
            {
                result[id] = old;
            }
        }
        if (down is not null)
            _log.LogWarning("Clan site not reachable ({Message}); using saved leagues where there are some", down);
        else
            _log.LogInformation("Clan Battles leagues: {Found} of {Asked} clans are in a league", answers.Count(a => a.League is not null), answers.Length);
        return result;
    }

    /// <summary>One clan's league; null when it has none. Throws for a network problem or an answer of an unexpected form.</summary>
    private async Task<ClanLeague?> FetchAsync(Region region, long clanId, CancellationToken ct)
    {
        using var resp = await http.GetAsync($"{Host(region)}/api/clanbase/{Key(clanId)}/claninfo/", ct).ConfigureAwait(false);
        if (resp.StatusCode == HttpStatusCode.NotFound) return null; // a clan the site does not know has no league
        resp.EnsureSuccessStatusCode();
        var json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        var league = Read(json, out var colour);
        if (league is null && colour is not null && !string.Equals(colour.Trim(), ClanLeagues.NoLeagueColour, StringComparison.OrdinalIgnoreCase))
            _log.LogWarning("Clan site: clan {ClanId} has the colour {Colour}, which is no league Foretop knows", clanId, colour);
        return league;
    }

    /// <summary>
    /// The league in a claninfo answer, from the clan's colour (see <see cref="ClanLeagues.FromColour"/>). A clan
    /// without a colour has no league; an answer without the clan itself is not one Foretop understands.
    /// </summary>
    internal static ClanLeague? Read(string json, out string? colour)
    {
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Object
            || !doc.RootElement.TryGetProperty("clanview", out var view) || view.ValueKind != JsonValueKind.Object
            || !view.TryGetProperty("clan", out var clan) || clan.ValueKind != JsonValueKind.Object)
            throw new JsonException("no clanview.clan in the answer");
        colour = clan.TryGetProperty("color", out var c) && c.ValueKind == JsonValueKind.String ? c.GetString() : null;
        return ClanLeagues.FromColour(colour);
    }

    private static string Key(long id) => id.ToString(CultureInfo.InvariantCulture);

    private static string ToCache(ClanLeague league) => ((int)league).ToString(CultureInfo.InvariantCulture);

    private static ClanLeague? FromCache(string? json) =>
        int.TryParse(json, NumberStyles.None, CultureInfo.InvariantCulture, out var n) && Enum.IsDefined((ClanLeague)n) ? (ClanLeague)n : null;
}
