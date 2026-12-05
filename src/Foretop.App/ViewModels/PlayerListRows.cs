using System.Globalization;
using Foretop.App.Services;
using Foretop.Core.Api;
using Foretop.Core.Data;
using Foretop.Core.Stats;

namespace Foretop.App.ViewModels;

/// <summary>
/// A player of one of the kept lists (favourites, recently viewed) as the pages show it: Player Search, Player
/// Profiles and the Dashboard. The figures are those of the last time the profile was on screen.
/// </summary>
public sealed class ListedPlayerRow(ListedPlayer player, bool isFavourite, DateTimeOffset now)
{
    public ListedPlayer Player { get; } = player;
    public bool IsFavourite { get; } = isFavourite;

    public string DisplayName => Anonymizer.Name(Player.Name);
    public string? ClanTagText => Anonymizer.Clan(Player.ClanTag) is { Length: > 0 } tag ? $"[{tag}]" : null;
    public string Server => Regions.Short(Player.Region);
    public bool Hidden => Player.Hidden;

    public int? Battles => Player.Battles;
    public double? WinRate => Player.WinRate;
    public double? Pr => Player.Pr;
    public DateTimeOffset At => Player.At;

    public string BattlesText => Player.Battles is int b ? b.ToString("N0", CultureInfo.CurrentCulture) : "—";
    public string WinRateText => PlayerFigures.Percent(Player.WinRate);
    public string PrText => PlayerFigures.Whole(Player.Pr);
    public double? WinRateRated => Player.Battles >= RatingScale.MinBattles ? Player.WinRate : null;
    public double? PrRated => Player.Battles >= RatingScale.MinBattles ? Player.Pr : null;
    public bool HasPr => PrRated is not null;

    /// <summary>"2 min ago".</summary>
    public string AtText { get; } = LiveBattleViewModel.Ago(player.At, now);

    public string StarTip => IsFavourite ? "Remove from favourites" : "Add to favourites";

    /// <summary>What the profile says in short, for a list that shows one line per player.</summary>
    public string Figures => Player.Hidden ? "Hidden profile"
        : Player.Battles is null or 0 ? "No battles"
        : $"{WinRateText} · PR {PrText}";

    /// <summary>The player as the lists keep it, from what a profile or a table row shows right now.</summary>
    public static ListedPlayer From(Region region, PlayerSummary p, DateTimeOffset at) => new(region, p.Name, p.AccountId, at)
    {
        ClanTag = p.ClanTag,
        Battles = p.Overall?.Battles,
        WinRate = p.Overall?.WinRate,
        Pr = p.Pr,
        Hidden = p.Hidden,
    };
}

/// <summary>How the player lists write their figures.</summary>
public static class PlayerFigures
{
    public static string Percent(double? value) => value is double v ? v.ToString("0.0", CultureInfo.CurrentCulture) + "%" : "—";
    public static string Whole(double? value) => value?.ToString("N0", CultureInfo.CurrentCulture) ?? "—";
}

/// <summary>A search of the search history, as Player Search lists it.</summary>
public sealed class SearchEntryRow(SearchEntry entry)
{
    public SearchEntry Entry { get; } = entry;

    /// <summary>What was typed. A name search may be the start of a player's name, so it is anonymised like one.</summary>
    public string Text => Entry.ByAccountId ? (Anonymizer.Enabled ? "Account ID" : Entry.Text) : Anonymizer.Name(Entry.Text);
    public bool ByAccountId => Entry.ByAccountId;
    public string Server => Entry.Region is { } region ? Regions.Short(region) : "All";
    public string Tip => (Entry.ByAccountId ? "Account ID " : "Name starting with ") + Text
                         + (Entry.Region is { } region ? " on " + Regions.Label(region) : " on all servers") + ": search again";
}
