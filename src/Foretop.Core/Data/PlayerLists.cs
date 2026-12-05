using System.Text.Json;
using System.Text.Json.Serialization;
using Foretop.Core.Api;

namespace Foretop.Core.Data;

/// <summary>
/// A player in one of the lists Foretop keeps for you (favourites, recently viewed), with the figures of the last
/// time the profile was on screen. <see cref="At"/>: when the profile was viewed, or the favourite was added.
/// </summary>
public sealed record ListedPlayer(Region Region, string Name, long? AccountId, DateTimeOffset At)
{
    public string? ClanTag { get; init; }
    public int? Battles { get; init; }
    public double? WinRate { get; init; }
    public double? Pr { get; init; }
    public bool Hidden { get; init; }

    /// <summary>The same player: the same name on the same server (names are unique per server, whatever the case).</summary>
    public bool Is(Region region, string name) => Region == region && string.Equals(Name, name, StringComparison.OrdinalIgnoreCase);
}

/// <summary>A search made on Player Search. <see cref="Region"/> null: on all servers.</summary>
public sealed record SearchEntry(string Text, bool ByAccountId, Region? Region, DateTimeOffset At)
{
    public bool Is(SearchEntry other) =>
        ByAccountId == other.ByAccountId && Region == other.Region && string.Equals(Text, other.Text, StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// The lists of players you keep or leave behind while using Foretop: favourites (until you remove them), recently
/// viewed profiles and the searches you made (both until you clear them, and no longer than the privacy retention,
/// see <see cref="PrivacyCleanup"/>). They are small, so each is one JSON value in the key-value table: no change to
/// the database format, and an older Foretop simply does not read them.
/// </summary>
public sealed class PlayerListStore(KvStore kv, Action<string>? warn = null)
{
    public const int MaxViewed = 200;
    public const int MaxSearches = 30;

    private const string FavouritesKey = "players.favourites";
    private const string ViewedKey = "players.viewed";
    private const string SearchesKey = "players.searches";

    private static readonly JsonSerializerOptions Options = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly object _gate = new();

    /// <summary>Raised after any of the lists changed (from the thread that changed it).</summary>
    public event Action? Changed;

    /// <summary>Favourites, by name.</summary>
    public IReadOnlyList<ListedPlayer> Favourites() =>
        Read<ListedPlayer>(FavouritesKey).OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ThenBy(p => p.Region).ToList();

    /// <summary>Recently viewed profiles, the last one first.</summary>
    public IReadOnlyList<ListedPlayer> Viewed() => Read<ListedPlayer>(ViewedKey);

    /// <summary>The searches made, the last one first.</summary>
    public IReadOnlyList<SearchEntry> Searches() => Read<SearchEntry>(SearchesKey);

    public bool IsFavourite(Region region, string name) => Read<ListedPlayer>(FavouritesKey).Any(p => p.Is(region, name));

    /// <summary>Adds the player to the favourites, or takes them out.</summary>
    public void SetFavourite(ListedPlayer player, bool favourite)
    {
        lock (_gate)
        {
            var list = Read<ListedPlayer>(FavouritesKey);
            var had = list.RemoveAll(p => p.Is(player.Region, player.Name)) > 0;
            if (!favourite && !had) return;
            if (favourite) list.Add(player);
            Write(FavouritesKey, list);
        }
        Changed?.Invoke();
    }

    /// <summary>
    /// A profile was on screen: it goes to the top of the recently viewed ones, and a favourite gets the figures seen
    /// now (it keeps the day it was added).
    /// </summary>
    public void AddViewed(ListedPlayer player)
    {
        lock (_gate)
        {
            var viewed = Read<ListedPlayer>(ViewedKey);
            viewed.RemoveAll(p => p.Is(player.Region, player.Name));
            viewed.Insert(0, player);
            if (viewed.Count > MaxViewed) viewed.RemoveRange(MaxViewed, viewed.Count - MaxViewed);
            Write(ViewedKey, viewed);

            var favourites = Read<ListedPlayer>(FavouritesKey);
            var index = favourites.FindIndex(p => p.Is(player.Region, player.Name));
            if (index >= 0)
            {
                favourites[index] = player with { At = favourites[index].At };
                Write(FavouritesKey, favourites);
            }
        }
        Changed?.Invoke();
    }

    public void ClearViewed() => Clear(ViewedKey);

    /// <summary>A search was made: it goes to the top of the search history (once, however often it is repeated).</summary>
    public void AddSearch(SearchEntry entry)
    {
        if (string.IsNullOrWhiteSpace(entry.Text)) return;
        lock (_gate)
        {
            var list = Read<SearchEntry>(SearchesKey);
            list.RemoveAll(entry.Is);
            list.Insert(0, entry with { Text = entry.Text.Trim() });
            if (list.Count > MaxSearches) list.RemoveRange(MaxSearches, list.Count - MaxSearches);
            Write(SearchesKey, list);
        }
        Changed?.Invoke();
    }

    public void ClearSearches() => Clear(SearchesKey);

    /// <summary>
    /// Removes recently viewed profiles and searches from before <paramref name="cut"/> (the privacy cleanup).
    /// Favourites stay: you put them there and can take them out. Returns how many entries were removed.
    /// </summary>
    public int Prune(DateTimeOffset cut)
    {
        int removed;
        lock (_gate)
        {
            var viewed = Read<ListedPlayer>(ViewedKey);
            var searches = Read<SearchEntry>(SearchesKey);
            var (v, s) = (viewed.RemoveAll(p => p.At < cut), searches.RemoveAll(e => e.At < cut));
            if (v > 0) Write(ViewedKey, viewed);
            if (s > 0) Write(SearchesKey, searches);
            removed = v + s;
        }
        if (removed > 0) Changed?.Invoke();
        return removed;
    }

    private void Clear(string key)
    {
        lock (_gate)
        {
            if (Read<JsonElement>(key).Count == 0) return;
            Write(key, new List<JsonElement>());
        }
        Changed?.Invoke();
    }

    private List<T> Read<T>(string key)
    {
        if (kv.Get(key) is not { } stored || string.IsNullOrWhiteSpace(stored.Value)) return [];
        try
        {
            return JsonSerializer.Deserialize<List<T>>(stored.Value, Options) ?? [];
        }
        catch (JsonException ex)
        {
            // A list that cannot be read starts empty again; the next change replaces what was stored.
            warn?.Invoke($"The stored list {key} could not be read and starts empty: {ex.Message}");
            return [];
        }
    }

    private void Write<T>(string key, List<T> list) => kv.Set(key, JsonSerializer.Serialize(list, Options));
}
