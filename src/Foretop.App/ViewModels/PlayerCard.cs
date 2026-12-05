using System.Globalization;
using System.Windows.Media;
using Foretop.Core.Clans;
using Foretop.Core.Stats;

namespace Foretop.App.ViewModels;

/// <summary>One line of the player card's table: a value in the ship of the battle and over the account, each in the
/// colour of its rating step (the text colour where a value is not rated).</summary>
public sealed record PlayerCardLine(string Label, string Ship, string Account, Brush ShipBrush, Brush AccountBrush);

/// <summary>One of the player's most played ships.</summary>
public sealed record PlayerCardShip(string Tier, string Name, string Battles, string WinRate, Brush WinRateBrush);

/// <summary>
/// What the side panel of a battle page shows for the selected player: the row's values laid out to read, not new
/// figures. Built anew whenever the row changes, so it follows the statistics filter and the game mode like the table.
/// </summary>
public sealed class PlayerCard
{
    private static readonly CultureInfo Culture = CultureInfo.CurrentCulture;

    public PlayerCard(PlayerRowViewModel row, IEnumerable<PlayerRowViewModel> battle, Func<long, ShipInfo?> ships, string accountLabel)
    {
        Row = row;
        var s = row.Summary;
        TeamText = row.IsSelf ? "You" : row.IsFriendly ? "Your team" : "Enemy team";
        AccountLabel = accountLabel == "ACCT" ? "ACCOUNT" : accountLabel;

        // Others of the same clan in this battle, on either team.
        var mates = string.IsNullOrEmpty(s.ClanTag)
            ? []
            : battle.Where(r => r != row && string.Equals(r.Summary.ClanTag, s.ClanTag, StringComparison.OrdinalIgnoreCase)).Select(r => r.Name).ToList();
        SameClan = mates.Count switch
        {
            0 => null,
            1 => $"Same clan as {mates[0]}",
            2 => $"Same clan as {mates[0]} and {mates[1]}",
            _ => $"Same clan as {mates[0]} and {mates.Count - 1} more",
        };

        var nation = row.Ship?.Nation is { Length: > 0 } n ? AnalyticsFilterViewModel.NationName(n) + " " : "";
        var kind = row.ShipClass switch
        {
            ShipClass.Destroyer => "destroyer", ShipClass.Cruiser => "cruiser", ShipClass.Battleship => "battleship",
            ShipClass.AirCarrier => "aircraft carrier", ShipClass.Submarine => "submarine", _ => "ship",
        };
        ShipLine = string.Join("  ·  ", new[]
        {
            $"In {row.ShipName}",
            row.Tier > 0 ? $"Tier {row.TierText} {nation}{kind}" : null,
            s.CreatedAt is { } created ? $"account since {created.LocalDateTime.Year}" : null,
        }.Where(x => x is not null));
        LeagueText = row.ClanLeague is { } league ? ClanLeagues.Label(league) + " in Clan Battles" : null;

        // The rating in this ship, in words.
        if (row.ShipPr is double pr)
        {
            PrText = row.ShipPrText;
            PrBrush = Colour(row.ShipPrRated, RatingMetric.PersonalRating, unrated: "TextDim");
            PrTitle = row.ShipPrRated is double rated
                ? $"{RatingScale.Label(RatingScale.Step(rated, RatingMetric.PersonalRating) ?? RatingStep.Average)} in this ship"
                : "Too few battles in this ship to rate";
            PrNote = $"Personal Rating over {row.ShipBattlesText} battles in {row.ShipNameShown}";
        }
        else
        {
            PrText = "—";
            PrBrush = RatingBrushConverter.Res("TextDim");
            PrTitle = row.State switch
            {
                LoadState.Hidden => "Hidden profile",
                LoadState.NotFound => "Player not found",
                LoadState.Bot => "Bot",
                LoadState.Error => "Statistics could not be loaded",
                LoadState.Ready when row.IsTestShip => "Ship in testing",
                LoadState.Ready => "No Personal Rating in this ship",
                _ => "Loading…",
            };
            PrNote = row.State switch
            {
                LoadState.Hidden => "This player keeps their statistics private.",
                LoadState.NotFound or LoadState.Error => s.StatusText ?? "",
                LoadState.Bot => "Bots have no statistics.",
                LoadState.Ready when row.IsTestShip => "A ship in testing has no ship statistics; the account's are below.",
                LoadState.Ready => "The rating needs Random battles in this ship and expected values for it.",
                _ => "",
            };
        }

        Lines =
        [
            Line("Battles", row.ShipBattlesText, row.BattlesText),
            Line("Win rate", row.ShipWinRateText, row.WinRateText, row.ShipWinRateRated, row.WinRateRated, RatingMetric.WinRate),
            Line("Average damage", row.ShipAvgDamageText, row.AvgDamageText),
            Line("Average XP", row.ShipAvgXpText, row.AvgXpText),
            Line("Ships destroyed per battle", row.ShipAvgFragsText, row.AvgFragsText),
            Line("Survived", row.ShipSurvivalText, row.SurvivalText),
            Line("Personal Rating", row.ShipPrText, row.PrText, row.ShipPrRated, row.Pr, RatingMetric.PersonalRating),
        ];

        DamageNote = row.ShipDamageRatioRated is double ratio
            ? $"Damage is {(ratio * 100).ToString("0", Culture)} % of what an average player deals in {row.ShipNameShown}."
            : null;

        // Only what Foretop itself has seen of the player: Wargaming publishes no recent statistics.
        RecentText = string.Join("  ·  ", new[] { Recent("Last 7 days", row.Recent7), Recent("Last 28 days", row.Recent28) }.Where(x => x is not null));
        if (RecentText.Length == 0) RecentText = null;

        Ships = (s.Ships ?? [])
            .Where(p => p.Totals.Battles > 0)
            .OrderByDescending(p => p.Totals.Battles)
            .Take(3)
            .Select(p =>
            {
                var info = ships(p.ShipId);
                return new PlayerCardShip(info?.TierRoman ?? "", info?.Name ?? $"Ship {p.ShipId}", p.Totals.Battles.ToString("N0", Culture),
                    p.Totals.WinRate is double wr ? wr.ToString("0.0", Culture) + "%" : "—",
                    Colour(p.Totals.Battles >= RatingScale.MinBattles ? p.Totals.WinRate : null, RatingMetric.WinRate));
            })
            .ToList();
    }

    /// <summary>The colour of a value's rating step; the text colour for a value that is not rated.</summary>
    private static Brush Colour(double? rated, RatingMetric metric, string unrated = "Text") =>
        RatingBrushConverter.Res(rated is double v ? RatingBrushConverter.Key(RatingScale.Step(v, metric) ?? RatingStep.Average) : unrated);

    private static PlayerCardLine Line(string label, string ship, string account, double? shipRated = null, double? accountRated = null,
        RatingMetric metric = RatingMetric.WinRate) => new(label, ship, account, Colour(shipRated, metric), Colour(accountRated, metric));

    private static string? Recent(string label, RecentStats? r) => r is null ? null
        : r.Totals.Battles == 0 ? $"{label}: no battles"
        : $"{label}: {r.Totals.Battles.ToString("N0", Culture)} battle{(r.Totals.Battles == 1 ? "" : "s")}, {(r.Totals.WinRate ?? 0).ToString("0.0", Culture)}% won";

    /// <summary>The row the card is about: name, clan tag and league, and the parameter of the page's commands.</summary>
    public PlayerRowViewModel Row { get; }

    public string TeamText { get; }
    public string? SameClan { get; }
    public string ShipLine { get; }
    public string? LeagueText { get; }

    public string PrText { get; }
    public Brush PrBrush { get; }
    public string PrTitle { get; }
    public string PrNote { get; }

    /// <summary>The heading of the account column: "ACCOUNT", or the statistics filter ("VIII+") while one is set.</summary>
    public string AccountLabel { get; }
    public IReadOnlyList<PlayerCardLine> Lines { get; }
    public string? DamageNote { get; }
    public string? RecentText { get; }
    public IReadOnlyList<PlayerCardShip> Ships { get; }
    public bool HasShips => Ships.Count > 0;
}
