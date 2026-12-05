using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Foretop.App.Charts;
using Foretop.Core.Personal;

namespace Foretop.App.ViewModels;

/// <summary>The three tabs of Analytics that show your own results; each has its parts.</summary>
public enum AnalyticsSection
{
    Performance,
    Ships,
    Tiers,
}

/// <summary>A part of a tab of your own results: one at a time fills the page, so the page never scrolls.</summary>
public enum AnalyticsPart
{
    Summary,
    LastBattle,
    Trends,
    Battles,
    Periods,
    BestShips,
    PerShip,
    CompareShips,
    Tiers,
    CompareTiers,
    PrTrend,
}

public sealed record PartOption(string Label, AnalyticsPart Part, AnalyticsSection Section, string Tip)
{
    public override string ToString() => Label;
}

/// <summary>What the page offers in place of a part that has nothing to show.</summary>
public enum PageMessageAction
{
    None,
    ShowAccount,
    ShowRecorded,
    ClearFilters,
}

/// <summary>
/// The page in parts: which tab of your own results (<see cref="Section"/>) and which of its parts (<see cref="Part"/>)
/// are on screen, the lists a page at a time, and what the page says in place of a part with nothing to show.
/// </summary>
public sealed partial class PersonalAnalyticsViewModel
{
    public static IReadOnlyList<PartOption> AllParts { get; } =
    [
        new("Summary", AnalyticsPart.Summary, AnalyticsSection.Performance, "Every figure of the selection"),
        new("Last battle", AnalyticsPart.LastBattle, AnalyticsSection.Performance, "The newest battle of the selection, value by value"),
        new("Trends", AnalyticsPart.Trends, AnalyticsSection.Performance, "A figure battle by battle, victories and defeats, damage per battle"),
        new("Battles", AnalyticsPart.Battles, AnalyticsSection.Performance, "Every battle of the selection, a page at a time"),
        new("Compare periods", AnalyticsPart.Periods, AnalyticsSection.Performance, "Two periods side by side"),
        new("Best and worst", AnalyticsPart.BestShips, AnalyticsSection.Ships, "Your best and worst performing ships"),
        new("Damage and win rate", AnalyticsPart.PerShip, AnalyticsSection.Ships, "Average damage and win rate per ship, tier or class"),
        new("Compare ships", AnalyticsPart.CompareShips, AnalyticsSection.Ships, "Ships of your choice side by side"),
        new("By tier", AnalyticsPart.Tiers, AnalyticsSection.Tiers, "Every tier in one table"),
        new("Compare tiers", AnalyticsPart.CompareTiers, AnalyticsSection.Tiers, "Two or three groups of tiers side by side"),
        new("PR over time", AnalyticsPart.PrTrend, AnalyticsSection.Tiers, "PR over your recorded battles, for several choices of tiers"),
    ];

    public static AnalyticsSection SectionOf(AnalyticsPart part) => AllParts.First(p => p.Part == part).Section;

    /// <summary>The parts that need dates or single battles, so recorded battles.</summary>
    public static bool NeedsRecorded(AnalyticsPart part) =>
        part is AnalyticsPart.LastBattle or AnalyticsPart.Trends or AnalyticsPart.Battles or AnalyticsPart.Periods;

    private readonly Dictionary<AnalyticsSection, AnalyticsPart> _lastPart = new()
    {
        [AnalyticsSection.Performance] = AnalyticsPart.Summary,
        [AnalyticsSection.Ships] = AnalyticsPart.BestShips,
        [AnalyticsSection.Tiers] = AnalyticsPart.Tiers,
    };

    /// <summary>The tab of your own results on screen; each keeps the part it showed last.</summary>
    [ObservableProperty] private AnalyticsSection _section;

    /// <summary>The part on screen.</summary>
    [ObservableProperty] private AnalyticsPart _part = AnalyticsPart.Summary;

    partial void OnSectionChanged(AnalyticsSection value)
    {
        Part = _lastPart[value];
        OnPropertyChanged(nameof(SectionParts));
        OnPropertyChanged(nameof(PartChoice));
    }

    partial void OnPartChanged(AnalyticsPart value)
    {
        var section = SectionOf(value);
        _lastPart[section] = value;
        Section = section;
        OnPropertyChanged(nameof(PartChoice));
        RaiseMessage();
    }

    /// <summary>The parts of the tab on screen (the list a narrow window offers instead of the buttons).</summary>
    public IReadOnlyList<PartOption> SectionParts => AllParts.Where(p => p.Section == Section).ToList();

    public PartOption? PartChoice
    {
        get => AllParts.FirstOrDefault(p => p.Part == Part);
        set { if (value is not null) Part = value.Part; }
    }

    // ------------------------------------------------------------------ lists a page at a time

    /// <summary>The battle table a page at a time, sorted by a click on a column header (newest first to start with).</summary>
    public SortedTable<PersonalRow> History { get; } = new(HistoryColumn, key => key is not ("Map" or "Ship" or "TypeText" or "Class" or "Result"));

    private static Func<PersonalRow, IComparable?>? HistoryColumn(string key) => key switch
    {
        "When" => r => r.When,
        "TypeText" => r => r.TypeText,
        "Map" => r => r.Map,
        "Ship" => r => r.Ship,
        "Tier" => r => r.Battle.Tier,
        "Class" => r => r.Class,
        "Result" => r => r.Result,
        "Damage" => r => r.Damage,
        "Kills" => r => r.Kills,
        "Deaths" => r => r.Deaths,
        "BaseXp" => r => r.Battle.BaseXp,
        "LifeTime" => r => r.Battle.LifeTime,
        "Rating" => r => r.Battle.Rating,
        _ => null,
    };

    /// <summary>The figures of the selection a page at a time (tiles that do not scroll).</summary>
    public PagedList<StatCard> CardPages { get; } = new();

    /// <summary>The values of the last battle a page at a time.</summary>
    public PagedList<PersonalFact> FactPages { get; } = new();

    /// <summary>The lines of the period comparison a page at a time.</summary>
    public PagedList<PeriodCompareRow> CompareRowPages { get; } = new();

    public BarPages ResultBarPages { get; } = new();
    public BarPages DamageBarPages { get; } = new();

    partial void OnResultBarsChanged(IReadOnlyList<ChartBar> value) => ResultBarPages.Set(value);
    partial void OnDamageBarsChanged(IReadOnlyList<ChartBar> value) => DamageBarPages.Set(value);

    /// <summary>Puts the lists that were rebuilt into their pages.</summary>
    private void ShowPages()
    {
        CardPages.Set(Cards.ToList(), firstPage: false);
        FactPages.Set(LastRows.ToList(), firstPage: false);
    }

    // ------------------------------------------------------------------ in place of a part

    /// <summary>
    /// What the page says in place of the part on screen, where it has nothing to show (no results yet, the account
    /// totals not loaded, a part that needs recorded battles while the whole account is chosen, filters that leave
    /// nothing); null while the part shows.
    /// </summary>
    public string? PageMessage => Message().Text;

    /// <summary>The button beside <see cref="PageMessage"/>.</summary>
    public PageMessageAction MessageAction => Message().Action;

    private (string? Text, PageMessageAction Action) Message()
    {
        if (IsRecordedSource && RecordedEmptyText is { } empty)
            return (empty, IsLoading ? PageMessageAction.None : PageMessageAction.ShowAccount);
        if (IsAccountSource && NeedsRecorded(Part))
            return ("This part goes battle by battle, so it needs the battles Foretop recorded: the account totals have no single battles and no dates.",
                PageMessageAction.ShowRecorded);
        if (IsAccountSource && Records.Count == 0)
            return (AccountTierNote.Length > 0 ? AccountTierNote : "Your account totals are not loaded.", PageMessageAction.ShowRecorded);
        if (Section == AnalyticsSection.Performance && HasData && !HasBattles)
            return (_global.NoMatch ? "These filters exclude each other: nothing matches." : "No battles match these filters.", PageMessageAction.ClearFilters);
        return (null, PageMessageAction.None);
    }

    private void RaiseMessage()
    {
        OnPropertyChanged(nameof(PageMessage));
        OnPropertyChanged(nameof(MessageAction));
    }

    partial void OnAccountTierNoteChanged(string value) => RaiseMessage();
    partial void OnEmptyTextChanged(string value) => RaiseMessage();
    partial void OnHasBattlesChanged(bool value) => RaiseMessage();
    partial void OnHasDataChanged(bool value) => RaiseMessage();
    partial void OnIsLoadingChanged(bool value) => RaiseMessage();

    [RelayCommand]
    private void MessageDo()
    {
        switch (MessageAction)
        {
            case PageMessageAction.ShowAccount: Filters.Source = AnalyticsSource.Account; break;
            case PageMessageAction.ShowRecorded: Filters.Source = AnalyticsSource.Recorded; break;
            case PageMessageAction.ClearFilters: Filters.ClearAllCommand.Execute(null); break;
        }
    }

    /// <summary>The text of the button beside <see cref="PageMessage"/>.</summary>
    public string MessageActionText => MessageAction switch
    {
        PageMessageAction.ShowAccount => "Show the whole account",
        PageMessageAction.ShowRecorded => "Show recorded battles",
        PageMessageAction.ClearFilters => "Clear filters",
        _ => "",
    };

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.PropertyName == nameof(MessageAction)) base.OnPropertyChanged(new PropertyChangedEventArgs(nameof(MessageActionText)));
    }
}
