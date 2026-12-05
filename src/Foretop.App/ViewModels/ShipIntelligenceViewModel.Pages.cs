using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Foretop.App.Charts;
using Foretop.App.Services;
using Foretop.Core.GameData;
using Foretop.Core.Stats;
using Microsoft.Extensions.Logging;

namespace Foretop.App.ViewModels;

/// <summary>The tabs of an open ship.</summary>
public enum ShipTab
{
    Overview,
    Armament,
    Armour,
    Equipment,
    Performance,
}

/// <summary>A plate of the turret armour as a chip: where it is, how thick, and the colour of its thickness.</summary>
public sealed record ArmourChip(string Label, string Thickness, Brush Swatch);

/// <summary>The part of the Armament tab a window too narrow for all three keeps on screen.</summary>
public enum ArmamentPart
{
    Guns,
    Shells,
    Defences,
}

/// <summary>The part of the equipment page a window too narrow for both keeps on screen.</summary>
public enum EquipmentPart
{
    Upgrades,
    Modules,
}

/// <summary>The part of the armour page a window too narrow for all three keeps on screen.</summary>
public enum ArmourPart
{
    Model,
    Layers,
    Plate,
}

/// <summary>A line of the upgrades list: an option of a slot (name, what it does), or the heading of a slot.</summary>
public sealed record UpgradeLine(string Name, string Effects, bool ShipSpecific, bool IsHeader = false);

/// <summary>
/// A line of the list of modules, of what the modules change and of the consumables: a label and up to three
/// values, or a heading with the names of the three columns. A wide line has one value across all three.
/// </summary>
public sealed record EquipLine(string Label, string A, string B = "", string C = "", string? Tag = null, bool IsHeader = false, bool Wide = false, bool Strong = false);

/// <summary>A zone of continuous anti-aircraft damage with a bar against the strongest zone of the ship.</summary>
public sealed record AaLine(string Label, string Reach, double BarScale, string Figures, string Tip);

/// <summary>
/// Ship Intelligence, the pages of the redesign: the paged ship list with the averages of all players, the tabs of an
/// open ship (overview, armament, the player's own results) and the ship picker of the armour and equipment pages.
/// </summary>
public sealed partial class ShipIntelligenceViewModel
{
    private static CultureInfo C => CultureInfo.CurrentCulture;

    // ------------------------------------------------------------------ ship list: pages and order

    /// <summary>The ships that pass the filters, a page at a time; the page is as long as the table is high.</summary>
    public PagedList<ShipRow> Pages { get; } = new();

    private readonly TableSort<ShipRow> _sort = new("Tier", true, Column, key => key is not ("Name" or "Nation" or "Availability" or "Reload" or "Detect"));

    public string SortKey => _sort.Key;
    public bool SortDescending => _sort.Descending;

    /// <summary>The order changed (a click on a header here, or the filters were cleared).</summary>
    public event Action? SortChanged;

    private static Func<ShipRow, IComparable?>? Column(string key) => key switch
    {
        "Tier" => r => r.Tier,
        "Name" => r => r.Name,
        "Nation" => r => r.Nation,
        "Availability" => r => r.Availability,
        "HitPoints" => r => r.HitPoints,
        "Range" => r => r.Range,
        "Reload" => r => r.Reload,
        "Speed" => r => r.Speed,
        "Detect" => r => r.Detect,
        "ArmourMax" => r => r.ArmourMax,
        "AvgDamage" => r => r.AvgDamage,
        "WinRate" => r => r.WinRate,
        "Frags" => r => r.Frags,
        _ => null,
    };

    /// <summary>A click on a column header: all ships that pass the filters are sorted, not only the page in view.</summary>
    public void SortBy(string key)
    {
        if (!_sort.Toggle(key)) return;
        ListShips(firstPage: true);
        SortChanged?.Invoke();
    }

    private void ListShips(bool firstPage)
    {
        // Rows holds the ships as the game data lists them: the highest tier first, by name within a tier. Sorting keeps
        // that order among equal values, so "by tier" is also "by name within the tier".
        Pages.Set(_sort.Apply(Rows.Where(PassesFilter)), firstPage);
        CountText = $"{Pages.Count.ToString("N0", C)} of {Rows.Count.ToString("N0", C)} ships";
        OnPropertyChanged(nameof(HasFilters));
    }

    /// <summary>A filter is set that hides ships the page shows when it is opened.</summary>
    public bool HasFilters => SearchText.Trim().Length > 0 || Nation != "All nations" || Tier != "All tiers" || Availability != "Obtainable ships" ||
                              !(ShowDD && ShowCA && ShowBB && ShowCV && ShowSS);

    [RelayCommand]
    private void ClearFilters()
    {
        _filtersHeld = true;
        try
        {
            (SearchText, Nation, Tier, Availability) = ("", "All nations", "All tiers", "Obtainable ships");
            (ShowDD, ShowCA, ShowBB, ShowCV, ShowSS) = (true, true, true, true, true);
        }
        finally
        {
            _filtersHeld = false;
        }
        ApplyFilter();
    }

    /// <summary>The filter panel of a narrow window is open.</summary>
    [ObservableProperty] private bool _isFiltersOpen;

    /// <summary>Several filters change at once: the list is filled once, afterwards.</summary>
    private bool _filtersHeld;

    // ------------------------------------------------------------------ averages of all players (the Personal Rating table)

    /// <summary>The averages of all players by ship; tests replace it.</summary>
    internal Func<CancellationToken, Task<IReadOnlyDictionary<long, ExpectedValues>>> ExpectedSource { get; set; }

    private IReadOnlyDictionary<long, ExpectedValues>? _expected;
    private bool _expectedAsked;

    /// <summary>
    /// The averages are asked for once, when the page is first shown with ship data: they come from the table Foretop
    /// already downloads for the Personal Rating (kept for a day), so this is no request of its own most of the time.
    /// </summary>
    private async Task LoadExpectedAsync()
    {
        if (_expectedAsked || Rows.Count == 0) return;
        _expectedAsked = true;
        try
        {
            _expected = await ExpectedSource(CancellationToken.None);
        }
        catch (Exception ex)
        {
            // Without the table the three columns stay empty; the next time the page is shown it is asked for again.
            _expectedAsked = false;
            _host.Loggers.CreateLogger<ShipIntelligenceViewModel>().LogWarning(ex, "The averages of all players could not be loaded for the ship list");
            return;
        }
        ApplyExpected();
    }

    private void ApplyExpected()
    {
        if (_expected is null) return;
        foreach (var r in Rows) r.Expected = _expected.GetValueOrDefault(r.Ship.Id);
        if (_sort.Key is "AvgDamage" or "WinRate" or "Frags") ListShips(firstPage: false);
        BuildPerformance();
    }

    // ------------------------------------------------------------------ ship picker (armour, equipment)

    [ObservableProperty] private string _pickText = "";

    /// <summary>The ships whose name starts with or contains the typed text, the obtainable ones first; eight at most.</summary>
    public ObservableCollection<ShipData> PickSuggestions { get; } = [];

    public bool HasPickSuggestions => PickSuggestions.Count > 0;

    partial void OnPickTextChanged(string value)
    {
        try
        {
            SuggestShips(value);
        }
        finally
        {
            OnPropertyChanged(nameof(HasPickSuggestions));
        }
    }

    private void SuggestShips(string value)
    {
        PickSuggestions.Clear();
        var q = value.Trim();
        if (q.Length < 2 || _loaded is null) return;
        var found = _loaded.Ships.Where(s => !s.IsTestShip && s.DisplayName.Contains(q, StringComparison.CurrentCultureIgnoreCase))
            .OrderBy(s => s.DisplayName.StartsWith(q, StringComparison.CurrentCultureIgnoreCase) ? 0 : 1).ThenBy(s => s.Obtainable ? 0 : 1)
            .ThenByDescending(s => s.Tier).ThenBy(s => s.DisplayName, StringComparer.CurrentCulture).Take(8);
        foreach (var s in found) PickSuggestions.Add(s);
    }

    /// <summary>Shows another ship on the armour or equipment page, without leaving it.</summary>
    [RelayCommand]
    private void Pick(ShipData? ship)
    {
        ship ??= PickSuggestions.FirstOrDefault();
        if (ship is null) return;
        PickText = "";
        if (ReferenceEquals(Current, ship)) return;
        Current = ship;
        BuildCurrent();
    }

    /// <summary>The ship on the page, in the box that chooses another: "Yamato · BB · X · Japan".</summary>
    public string PickHint => Current is { } s ? $"{s.DisplayName} · {CurrentBrief}" : "Ship name";

    /// <summary>"BB · X · Japan" behind the name of the ship on the armour and equipment pages.</summary>
    public string CurrentBrief => Current is { } s
        ? $"{ShipLabels.ClassShort(ShipInfo.ParseClass(s.Species))} · {ShipLabels.TierMark(s.Tier)} · {s.NationName}"
        : "";

    // ------------------------------------------------------------------ an open ship: head and tabs

    [ObservableProperty] private ShipTab _tab = ShipTab.Overview;

    /// <summary>
    /// What the page shows under its head: "List", "Profile" (the overview, armament and results of an open ship),
    /// "Armour" and "Equipment" (the page of that name, or that tab of an open ship: the same view), "Statistics"
    /// or "Comparison".
    /// </summary>
    public string Body => Head switch
    {
        "Ship" => Tab switch { ShipTab.Armour => "Armour", ShipTab.Equipment => "Equipment", _ => "Profile" },
        "Picker" => Section.ToString(),
        var head => head,
    };

    partial void OnTabChanged(ShipTab value)
    {
        OnPropertyChanged(nameof(Body));
        if (value == ShipTab.Armour) _ = LoadArmourMeshAsync();
        if (value == ShipTab.Armament) BuildCurve();
    }

    public string TierChip => Current is { } s ? "Tier " + ShipLabels.TierMark(s.Tier) : "";
    public ShipClass CurrentClass => ShipInfo.ParseClass(Current?.Species);
    public string ClassChip => Current is { } s ? $"{ShipLabels.ClassShort(CurrentClass)} {ShipLabels.ClassName(s.Species)}" : "";
    public string CommissionedText => Current switch
    {
        { Year: { Length: > 0 } y, IsPaperShip: true } => $"Designed {y} · paper ship",
        { Year: { Length: > 0 } y } => "Commissioned " + y,
        { IsPaperShip: true } => "Paper ship",
        _ => "",
    };

    /// <summary>The six figures under the head; in a narrow window the last ones step out.</summary>
    [ObservableProperty] private IReadOnlyList<ProfileTile> _tiles = [];

    /// <summary>General characteristics, main armament and the lines of "More", a page at a time in the card of the overview.</summary>
    public PagedList<FactRow> FactPages { get; } = new();

    /// <summary>The tag of a line that heads a part of a list of facts (the FactLine template draws it as a heading).</summary>
    public const string FactSectionTag = "section";

    /// <summary>The configuration the figures are for, in the head of a card.</summary>
    public string ConfigText => UseTop ? "fully upgraded" : "stock";

    private void BuildTiles(ShipData s, ShipConfig c)
    {
        var m = c.Main;
        Tiles =
        [
            new("HIT POINTS", ShipFacts.N0(c.HitPoints), c.TorpedoProtection is double tp ? $"torpedo protection {ShipFacts.Pct(tp)}" : null, null, 0,
                "Hit points of the hull. Torpedo protection: the share of torpedo damage the bulge takes off."),
            new("MAIN BATTERY", ShipFacts.MainSummary(c), m is null ? ShipLabels.ClassName(s.Species) : $"{ShipFacts.Turrets(m)} · reload {ShipFacts.Sec(m.Reload)}", null, 0,
                m is null ? "This ship has no main battery guns." : $"{ShipFacts.Turrets(m)} {m.GunName}"),
            new("FIRING RANGE", ShipFacts.Km(m?.Range), m?.Dispersion is double d ? $"dispersion {d.ToString("0", C)} m" : null, null, 4,
                "Maximum range of the main battery, and how wide its shells spread at that range."),
            new("MAXIMUM SPEED", ShipFacts.Kn(c.MaxSpeed), c.EnginePower is double hp ? $"{hp.ToString("N0", C)} hp" : null, null, 3, "Top speed and engine power."),
            new("DETECTABILITY", ShipFacts.Km(c.DetectSea), c.DetectAir is double air ? $"by sea · {ShipFacts.Km(air)} by air" : "by sea", null, 1,
                "The distance at which other ships and aircraft see this ship."),
            new("ARMOUR", ShipFacts.ArmourRange(c), s.Armour.Count(p => p.Thickness > 0) is var plates and > 0 ? $"{plates} plates" : null, null, 2,
                "The thinnest and the thickest plate of the hull's armour model."),
        ];
        var facts = new List<FactRow>(ShipFacts.General(c).Rows);
        if (c.DetectFiringInSmoke is double smoke) facts.Insert(7, new("Detectability when firing in smoke", ShipFacts.Km(smoke)));
        if (c.TorpedoProtection is double t) facts.Insert(2, new("Torpedo protection", ShipFacts.Pct(t)));
        if (m is not null)
        {
            facts.Add(new("MAIN ARMAMENT", "", FactSectionTag));
            facts.Add(new("Turrets", $"{ShipFacts.Turrets(m)}, {ShipFacts.Mm(m.Calibre)}"));
            facts.Add(new("Reload time", ShipFacts.Sec(m.Reload)));
            facts.Add(new("180° turn time", ShipFacts.Sec(m.Turn180)));
            facts.Add(new("Dispersion at maximum range", (m.Dispersion is double disp ? disp.ToString("0", C) + " m" : ShipFacts.Missing) +
                                                         (m.Sigma is double sigma ? $" · sigma {sigma.ToString("0.0#", C)}" : "")));
            foreach (var shell in m.Shells)
                facts.Add(new($"{(shell.Type == "CS" ? "SAP" : shell.Type)} shell", $"{ShipFacts.N0(shell.Damage)} dmg · " +
                    (shell.Type == "HE" && shell.FireChance is double fire ? $"fire {ShipFacts.Pct(Math.Round(fire * 100, 1))}" : $"{shell.Velocity.ToString("N0", C)} m/s")));
            facts.Add(new("Overmatches plates under", ShipFacts.Mm(Math.Round(Ballistics.OvermatchThreshold(m.Calibre), 1)), "calculated"));
        }
        // "More" repeats nothing the list above has: concealment and mobility are there in single lines already.
        facts.Add(new("MORE", "", FactSectionTag));
        facts.AddRange(ShipFacts.Summary(s, c, _host.ShipData.Data?.Upgrades ?? []).Where(r => r.Label is not ("Concealment" or "Mobility")));
        // The description stands beside the picture; a window too narrow for that card still has it here.
        if (s.Description is { Length: > 0 } about) facts.Add(new("About", about));
        FactPages.Set(facts, firstPage: true);
        OnPropertyChanged(nameof(ConfigText));
        OnPropertyChanged(nameof(TierChip));
        OnPropertyChanged(nameof(CurrentClass));
        OnPropertyChanged(nameof(ClassChip));
        OnPropertyChanged(nameof(CommissionedText));
        OnPropertyChanged(nameof(CurrentBrief));
    }

    // ------------------------------------------------------------------ armament

    [ObservableProperty] private IReadOnlyList<FactRow> _mainFacts = [];

    /// <summary>The part of the Armament tab a window too narrow for all three keeps on screen.</summary>
    [ObservableProperty] private ArmamentPart _part;
    [ObservableProperty] private string _gunTitle = "";
    [ObservableProperty] private IReadOnlyList<ArmourChip> _turretChips = [];
    [ObservableProperty] private IReadOnlyList<GunMount> _mainMounts = [];
    [ObservableProperty] private IReadOnlyList<GunMount> _torpedoMounts = [];
    [ObservableProperty] private ShellCard? _shell;
    [ObservableProperty] private IReadOnlyList<ChartSeries> _curve = [];
    [ObservableProperty] private double? _curveReference;
    [ObservableProperty] private string _curveReferenceText = "";
    [ObservableProperty] private string _curveNote = "";
    [ObservableProperty] private string _secondaryTitle = "";
    [ObservableProperty] private IReadOnlyList<FactRow> _secondaryFacts = [];
    [ObservableProperty] private IReadOnlyList<AaLine> _aaLines = [];
    [ObservableProperty] private string _aaTitle = "";
    [ObservableProperty] private IReadOnlyList<FactRow> _aaFacts = [];
    [ObservableProperty] private IReadOnlyList<FactRow> _torpedoFacts = [];
    [ObservableProperty] private IReadOnlyList<string> _gunNotes = [];

    public bool HasMainBattery => MainFacts.Count > 0;
    public bool HasTurretArmour => TurretChips.Count > 0;
    public bool HasSecondaries => SecondaryFacts.Count > 0;
    public bool HasAntiAir => AaLines.Count > 0 || AaFacts.Count > 0;
    public bool HasGunNotes => GunNotes.Count > 0;

    /// <summary>What "salvo" and "per minute" of a shell assume.</summary>
    public string TheoryNote => "Salvo and per minute are theoretical: every shell hits for full damage.";
    public bool HasTorpedoes => TorpedoFacts.Count > 0;

    /// <summary>The drawing of the firing arcs shows the torpedo launchers instead of the main battery.</summary>
    [ObservableProperty] private bool _arcsOfTorpedoes;

    partial void OnArcsOfTorpedoesChanged(bool value)
    {
        OnPropertyChanged(nameof(ArcMounts));
        OnPropertyChanged(nameof(ArcMountName));
    }

    private IReadOnlyList<GunMount> ArcSource => ArcsOfTorpedoes || !MainMounts.Any(m => m.Yaw is not null) ? TorpedoMounts : MainMounts;
    public IReadOnlyList<GunMount> ArcMounts => ArcSource;
    public string ArcMountName => ReferenceEquals(ArcSource, TorpedoMounts) && TorpedoMounts.Count > 0 ? "Launcher" : "Turret";

    /// <summary>The hull model gave the mounts their places: there is something to draw.</summary>
    public bool HasArcs => MainMounts.Any(m => m.Yaw is not null) || TorpedoMounts.Any(m => m.Yaw is not null);
    public bool CanChooseArcs => MainMounts.Any(m => m.Yaw is not null) && TorpedoMounts.Any(m => m.Yaw is not null);
    public HullBox? HullBox => Current?.Hull;
    public bool HasCurve => Shell is { Penetration.Count: > 0 };

    /// <summary>Another shell of the main battery in the card of the Armament tab.</summary>
    [RelayCommand]
    private void ShowShell(ShellCard? card)
    {
        if (card is not null) Shell = card;
    }

    partial void OnShellChanged(ShellCard? value)
    {
        OnPropertyChanged(nameof(HasCurve));
        _curveFor = null;
        if (Tab == ShipTab.Armament) BuildCurve();
    }

    private void BuildArmament(ShipData s, ShipConfig c)
    {
        var m = c.Main;
        GunTitle = m?.GunName ?? "";
        MainMounts = m?.Mounts ?? [];
        TorpedoMounts = c.Torpedoes?.Mounts ?? [];
        MainFacts = m is null
            ? []
            :
            [
                new("Turrets", string.Join(" + ", m.Turrets.Select(t => $"{t.Count} × {t.Barrels} {(t.Barrels == 1 ? "gun" : "guns")}"))),
                new("Calibre", ShipFacts.Mm(m.Calibre)),
                new("Reload time", ShipFacts.Sec(m.Reload)),
                new("180° turn time", ShipFacts.Sec(m.Turn180)),
                new("Firing arc", Arcs(m.Mounts)),
                new("Maximum range", ShipFacts.Km(m.Range)),
                new("Dispersion at maximum range", m.Dispersion is double d ? d.ToString("0", C) + " m" : ShipFacts.Missing),
                new("Sigma", ShipFacts.N(m.Sigma, "0.0#")),
            ];
        TurretChips = m?.TurretArmour.GroupBy(p => p.Title).Select(g => new ArmourChip(g.Key,
            string.Join(" · ", g.Select(p => p.Thickness).Distinct().OrderByDescending(t => t).Select(t => t.ToString("0", C))), ArmourBrush(g.Max(p => p.Thickness)))).ToList() ?? [];
        OnPropertyChanged(nameof(HasMainBattery));
        OnPropertyChanged(nameof(HasTurretArmour));

        // The shell on screen stays the same kind (AP, HE, SAP) when the configuration or the ship changes.
        var kind = Shell?.Kind;
        Shell = Shells.FirstOrDefault(x => x.Kind == kind) ?? Shells.FirstOrDefault();

        var sec = c.Secondary;
        SecondaryTitle = sec is null ? "none" : ShipFacts.Km(sec.Range);
        // A kind of gun is two lines: the gun with its mounts and reload, then its shell with what that does.
        var secondary = new List<FactRow>();
        foreach (var g in sec?.Groups ?? [])
        {
            secondary.Add(new(g.GunName.Length > 0 ? ShortGun(g.GunName) : $"{g.Calibre.ToString("0", C)} mm", $"{g.Mounts} × {g.Barrels}" + (g.Reload is double r ? " · " + ShipFacts.Sec(r) : "")));
            if (g.Shell is not { } x) continue;
            secondary.Add(new($"{g.Calibre.ToString("0", C)} mm {(x.Type == "CS" ? "SAP" : x.Type)}", string.Join(" · ", new[]
            {
                ShipFacts.N0(x.Damage) + " dmg",
                x.FireChance is double f ? "fire " + ShipFacts.Pct(Math.Round(f * 100, 1)) : null,
                (x.HePenetration ?? x.SapPenetration) is double pen and > 0 ? "pen " + ShipFacts.Mm(pen) : null,
            }.Where(t => t is not null))));
        }
        if (sec?.Groups.Select(g => g.Dispersion).FirstOrDefault(d => d is not null) is double sd)
            secondary.Add(new($"Dispersion at {ShipFacts.Km(sec.Range)}", sd.ToString("0", C) + " m" + (sec.Sigma is double sg ? $" · sigma {sg.ToString("0.0#", C)}" : "")));
        SecondaryFacts = secondary;

        var aa = c.AntiAir;
        AaTitle = aa is null ? "none" : ShipFacts.Km(aa.MaxRange);
        var strongest = aa?.Zones.Select(z => z.Dps).DefaultIfEmpty(0).Max() ?? 0;
        AaLines = aa?.Zones.Select(z => new AaLine(z.Band switch { "near" => "Short", "medium" => "Medium", _ => "Long" }, ShipFacts.Km(z.MaxRange),
            strongest > 0 ? z.Dps / strongest : 0, $"{z.Dps.ToString("N0", C)}/s · {ShipFacts.Pct(Math.Round(z.HitChance * 100))}",
            $"Continuous damage between {ShipFacts.Km(z.MinRange)} and {ShipFacts.Km(z.MaxRange)}: {z.Dps.ToString("N0", C)} per second, hit chance {ShipFacts.Pct(Math.Round(z.HitChance * 100))}.")).ToList() ?? [];
        AaFacts = aa is { FlakClouds: > 0 }
            ? [new("Flak bursts", $"{aa.FlakClouds} × {aa.FlakDamage.ToString("N0", C)}" + (aa.FlakFrom is double from ? $" from {ShipFacts.Km(from)}" : ""))]
            : aa is null ? [] : [new("Flak bursts", "none")];

        var t = c.Torpedoes;
        TorpedoFacts = t is null
            ? []
            :
            [
                new("Launchers", string.Join(" + ", t.Launchers.Select(l => $"{l.Count} × {l.Barrels}")) + " · " + ShipFacts.Sec(t.Reload)),
                new(t.TorpedoName.Length > 0 ? t.TorpedoName : "Torpedo", $"{ShipFacts.N0(t.Damage)} dmg · {ShipFacts.Kn(t.Speed)} · {ShipFacts.Km(t.Range)}"),
                new("Seen from", ShipFacts.Km(t.Detectability) + (t.FloodChance is double fl ? $" · flooding {ShipFacts.Pct(fl)}" : "")),
            ];

        // A ship without launchers says so where its other weapons are listed; one with them has a card for them.
        if (t is null && aa is not null) AaFacts = [.. AaFacts, new("Torpedoes", "none")];
        OnPropertyChanged(nameof(HasTorpedoes));
        OnPropertyChanged(nameof(HasSecondaries));
        OnPropertyChanged(nameof(HasAntiAir));
        GunNotes = Notes(m);
        OnPropertyChanged(nameof(HasGunNotes));
        ArcsOfTorpedoes = ArcsOfTorpedoes && TorpedoMounts.Any(x => x.Yaw is not null);
        OnPropertyChanged(nameof(ArcMounts));
        OnPropertyChanged(nameof(HasArcs));
        OnPropertyChanged(nameof(CanChooseArcs));
        OnPropertyChanged(nameof(HullBox));
        _curveFor = null;
        if (Tab == ShipTab.Armament) BuildCurve();
    }

    /// <summary>
    /// The gun without its mount: "155 mm/60 3rd Year Type in a triple turret" is "155 mm/60 3rd Year Type" in a line
    /// that says "2 × 3" itself.
    /// </summary>
    internal static string ShortGun(string name)
    {
        foreach (var mark in new[] { " in a ", " in an ", " on a ", " on an " })
            if (name.IndexOf(mark, StringComparison.OrdinalIgnoreCase) is var at and > 0) return name[..at];
        return name;
    }

    /// <summary>"300° per turret" where all turrets train alike, else each turret's arc in the game's order.</summary>
    private static string Arcs(IReadOnlyList<GunMount> mounts)
    {
        if (mounts.Count == 0) return ShipFacts.Missing;
        var arcs = mounts.Select(x => Math.Round(x.Arc)).ToList();
        return arcs.Distinct().Count() == 1
            ? $"{arcs[0].ToString("0", C)}°" + (mounts.Count > 1 ? " per turret" : "")
            : string.Join(" · ", arcs.Select(a => a.ToString("0", C) + "°"));
    }

    private static List<string> Notes(MainBattery? m)
    {
        var notes = new List<string>();
        if (m is null) return notes;
        var calibre = m.Calibre.ToString("0", C);
        var ap = m.Shells.FirstOrDefault(x => x.Type == "AP");
        var he = m.Shells.FirstOrDefault(x => x.Type == "HE");
        var sap = m.Shells.FirstOrDefault(x => x.Type == "CS");
        if (ap is not null || sap is not null)
            notes.Add($"{calibre} mm {(ap is not null ? "AP" : "SAP")} goes through any plate thinner than {ShipFacts.Mm(Math.Round(Ballistics.OvermatchThreshold(m.Calibre), 1))} whatever the angle (overmatch: calibre ÷ 14.3).");
        if (he is { HePenetration: > 0 } h)
            notes.Add($"HE damages plates up to {ShipFacts.Mm(h.HePenetration)} thick at any range" +
                      (h.FireChance is double f ? $"; each shell that hits has a {ShipFacts.Pct(Math.Round(f * 100, 1))} chance to start a fire." : "."));
        if (sap is { SapPenetration: > 0 } sp) notes.Add($"SAP goes through {ShipFacts.Mm(sp.SapPenetration)} at any range and starts no fires.");
        return notes;
    }

    private string? _curveFor;

    /// <summary>
    /// The penetration of the shell on screen by range, for the chart. Calculated when the Armament tab shows it, once
    /// for a shell: every point is a simulated flight.
    /// </summary>
    private void BuildCurve()
    {
        var card = Shell;
        var key = card is null || Current is null ? null : $"{Current.Name}|{UseTop}|{card.Name}";
        if (key == _curveFor) return;
        _curveFor = key;
        if (card?.Data is not { Type: "AP", Krupp: > 0 } shell || card.Range <= 0)
        {
            Curve = [];
            CurveReference = null;
            CurveReferenceText = "";
            CurveNote = card?.Data switch
            {
                { Type: "HE", HePenetration: > 0 } he => $"HE penetration does not change with range: {ShipFacts.Mm(he.HePenetration)} at any distance.",
                { Type: "CS", SapPenetration: > 0 } sap => $"SAP penetration does not change with range: {ShipFacts.Mm(sap.SapPenetration)} at any distance.",
                _ => "",
            };
            return;
        }
        var points = new List<ChartPoint>();
        var step = card.Range > 16 ? 2.5 : 1.0;
        for (var km = step; km < card.Range - 0.05; km += step) Add(km, points.Count == 0 || km % 5 == 0);
        Add(Math.Round(card.Range, 2), true);
        // Under the axis stand the two ends and the round ranges between them; every point tells its own on hover.
        void Add(double km, bool labelled)
        {
            if (Ballistics.At(shell, km) is not { } p) return;
            var label = ShipFacts.Km(km);
            points.Add(new ChartPoint(km, p.BeltPenetration, labelled ? label : null,
                $"{label}: {Math.Round(p.BeltPenetration).ToString("N0", C)} mm · flight {ShipFacts.Sec(Math.Round(p.FlightTime, 1))} · falls at {p.FallAngle.ToString("0.0", C)}°"));
        }
        Curve = points.Count >= 2 ? [new ChartSeries(card.Name, RatingBrushConverter.Res("Accent"), points)] : [];
        // The ship's own thickest citadel belt as a yardstick, where it has one.
        var belt = Current?.Armour.Where(p => p.Zone == "Citadel" && p.Thickness > 0 && p.Title.Contains("Belt", StringComparison.OrdinalIgnoreCase))
            .Select(p => p.Thickness).DefaultIfEmpty(0).Max() ?? 0;
        CurveReference = belt > 0 && points.Count >= 2 ? belt : null;
        CurveReferenceText = belt > 0 ? $"{Current!.DisplayName} belt {belt.ToString("0", C)} mm" : "";
        CurveNote = "Penetration is calculated for vertical armour hit at the angle of fall.";
    }

    // ------------------------------------------------------------------ armour: lists a page at a time

    /// <summary>The part of the armour page a window too narrow for all three keeps on screen.</summary>
    [ObservableProperty] private ArmourPart _armourPart;

    /// <summary>The panel beside the model shows the table of all plates instead of the plate that is selected.</summary>
    [ObservableProperty] private bool _showArmourTable;

    /// <summary>The layers of the model that can be shown and hidden.</summary>
    public PagedList<ZoneToggle> ZonePages { get; } = new();

    /// <summary>All plates of the hull by zone, thickest first.</summary>
    public PagedList<ArmourRow> ArmourPages { get; } = new();

    /// <summary>Where the plate that is selected sits: the lines of its card before the game mechanics.</summary>
    public IReadOnlyList<FactRow> PlateFacts => SelectedPlate.TakeWhile(r => r.Tag != FactSectionTag).ToList();

    /// <summary>What it takes to get through the selected plate: the heading and its lines. Empty for a plate without thickness.</summary>
    public IReadOnlyList<FactRow> PlateMechanics => SelectedPlate.SkipWhile(r => r.Tag != FactSectionTag).ToList();

    public bool HasPlate => SelectedPlateKey is not null;

    partial void OnArmourRowsChanged(IReadOnlyList<ArmourRow> value) => ArmourPages.Set(value, firstPage: true);

    partial void OnSelectedPlateChanged(IReadOnlyList<FactRow> value)
    {
        OnPropertyChanged(nameof(PlateFacts));
        OnPropertyChanged(nameof(PlateMechanics));
        OnPropertyChanged(nameof(HasPlate));
        OnPropertyChanged(nameof(ArmourStatus));
        // A click on a plate is a question about that plate: the panel answers it, also when the table was open.
        if (value.Count > 0) ShowArmourTable = false;
    }

    /// <summary>The line under the model.</summary>
    public string ArmourStatus => HasPlate ? $"{SelectedPlateTitle} selected" : "Click a plate to see what it is";

    // ------------------------------------------------------------------ equipment: two lists, a page at a time

    /// <summary>The upgrade options of every slot under the slot's heading.</summary>
    public PagedList<UpgradeLine> UpgradePages { get; } = new();

    /// <summary>Modules, what they change between stock and fully upgraded, and the consumables.</summary>
    public PagedList<EquipLine> EquipPages { get; } = new();

    [ObservableProperty] private EquipmentPart _equipPart;

    partial void OnUpgradeColumnsChanged(IReadOnlyList<UpgradeColumn> value) =>
        UpgradePages.Set(value.SelectMany(c => c.Options.Select(o => new UpgradeLine(o.Name, o.Effects, o.ShipSpecific)).Prepend(new UpgradeLine(c.Title, "", false, true))).ToList(),
            firstPage: true);

    partial void OnModulesChanged(IReadOnlyList<ModuleRow> value) => ListEquipment();
    partial void OnDifferencesChanged(IReadOnlyList<DiffRow> value) => ListEquipment();
    partial void OnConsumablesChanged(IReadOnlyList<FactRow> value) => ListEquipment();

    private void ListEquipment()
    {
        var lines = new List<EquipLine> { new("MODULES", "MODULE", "RESEARCH", "CREDITS", IsHeader: true) };
        lines.AddRange(Modules.Select(m => new EquipLine(m.Type, m.Name, m.Research, m.Credits, m.Top ? "top" : m.Stock ? "stock" : null)));
        if (Modules.Count == 0) lines.Add(new("", "The game data lists no modules for this ship.", Wide: true));
        lines.Add(new("MODULES CHANGE", "STOCK", "UPGRADED", "CHANGE", IsHeader: true));
        lines.AddRange(Differences.Select(d => new EquipLine(d.Label, d.Stock, d.Top, d.Change, Strong: true)));
        if (Differences.Count == 0) lines.Add(new("", "Stock and fully upgraded are identical.", Wide: true));
        lines.Add(new("CONSUMABLES", "ONE OF", IsHeader: true));
        lines.AddRange(Consumables.Select(c => new EquipLine(c.Label, c.Value, Wide: true)));
        if (Consumables.Count == 0) lines.Add(new("", "This ship has no consumables.", Wide: true));
        EquipPages.Set(lines, firstPage: true);
    }

    // ------------------------------------------------------------------ comparison: pages

    /// <summary>The lines of the comparison, as many as the card is high for.</summary>
    public PagedList<CompareRow> ComparePages { get; } = new();

    partial void OnComparisonRowsChanged(IReadOnlyList<CompareRow> value) => ComparePages.Set(value, firstPage: false);

    // ------------------------------------------------------------------ your ships: pages and order

    /// <summary>The user's own ships that match the find box, a page at a time.</summary>
    public PagedList<OwnShipRow> OwnPages { get; } = new();

    private readonly TableSort<OwnShipRow> _ownSort = new("Battles", true, OwnColumn, key => key is not ("Name" or "Nation"));

    public string OwnSortKey => _ownSort.Key;
    public bool OwnSortDescending => _ownSort.Descending;
    public event Action? OwnSortChanged;

    [ObservableProperty] private string _ownFind = "";

    partial void OnOwnFindChanged(string value) => ListOwnShips(firstPage: true);

    private static Func<OwnShipRow, IComparable?>? OwnColumn(string key) => key switch
    {
        "Name" => r => r.Name,
        "Tier" => r => r.Tier,
        "Nation" => r => r.Nation,
        "Battles" => r => r.Battles,
        "WinRate" => r => r.WinRate,
        "AvgDamage" => r => r.AvgDamage,
        "AvgXp" => r => r.AvgXp,
        "AvgFrags" => r => r.AvgFrags,
        "Survival" => r => r.Survival,
        "Pr" => r => r.Pr,
        "LastBattle" => r => r.LastBattle,
        _ => null,
    };

    public void SortOwnBy(string key)
    {
        if (!_ownSort.Toggle(key)) return;
        ListOwnShips(firstPage: true);
        OwnSortChanged?.Invoke();
    }

    private void ListOwnShips(bool firstPage)
    {
        var q = OwnFind.Trim();
        OwnPages.Set(_ownSort.Apply(OwnShips.Where(o => q.Length == 0 || o.Name.Contains(q, StringComparison.CurrentCultureIgnoreCase) ||
                                                        o.Nation.Contains(q, StringComparison.CurrentCultureIgnoreCase) ||
                                                        o.Class.Contains(q, StringComparison.CurrentCultureIgnoreCase))), firstPage);
        OwnEmpty = OwnPages.Count > 0 ? null : StatsLoading ? "Loading your ships…" : StatsMessage ?? (OwnShips.Count > 0 ? "No ship of yours matches the text." : null);
    }

    /// <summary>What the table says where it lists nothing.</summary>
    [ObservableProperty] private string? _ownEmpty;

    /// <summary>All ships of the account, from the open ship's results.</summary>
    [RelayCommand]
    private void ShowOwnShips()
    {
        OwnFind = "";
        Section = ShipSection.Statistics;
    }

    // ------------------------------------------------------------------ results: all players and the user's own

    [ObservableProperty] private IReadOnlyList<ProfileTile> _serverTiles = [];
    [ObservableProperty] private string _serverNote = "";
    [ObservableProperty] private IReadOnlyList<ProfileTile> _ownTiles = [];
    [ObservableProperty] private string _ownTitle = "";
    [ObservableProperty] private string _ownNote = "";

    /// <summary>The Battle History is asked for with the ship's name in its find box.</summary>
    public event Action<string>? BattlesRequested;

    [RelayCommand]
    private void OpenBattles()
    {
        if (Current is { } s) BattlesRequested?.Invoke(s.DisplayName);
    }

    private void BuildPerformance()
    {
        if (Current is not { } s) return;
        var e = _expected?.GetValueOrDefault(s.Id);
        ServerTiles = e is null
            ? []
            :
            [
                new("AVG DMG", e.AvgDamage.ToString("N0", C), "per battle", null, 0, "Average damage of all players in this ship, Random battles."),
                new("WIN RATE", ShipFacts.N(e.WinRate, "0.0") + "%", "all players", null, 0, "Win rate of all players in this ship, Random battles."),
                new("FRAGS", e.AvgFrags.ToString("0.00", C), "per battle", null, 0, "Ships destroyed per battle by all players in this ship, Random battles."),
            ];
        ServerNote = e is not null
            ? "The averages wows-numbers publishes for this ship. A Personal Rating compares a player with them."
            : _expected is null
                ? "The averages of all players are not loaded yet."
                : "wows-numbers publishes no averages for this ship, so it has no Personal Rating either.";

        var own = OwnShips.FirstOrDefault(o => o.Ship?.Id == s.Id);
        OwnTitle = _host.Settings.Current.PlayerName is { Length: > 0 } name ? Anonymizer.Name(name) : "";
        if (own is null || own.Battles == 0)
        {
            OwnTiles = [];
            OwnNote = StatsLoading ? "Loading your results…"
                : StatsMessage ?? (OwnShips.Count > 0 ? "No Random battles in this ship on your account." : "Your results are not loaded yet.");
            return;
        }
        var rated = own.Battles >= RatingScale.MinBattles;
        string Against(double? mine, double? theirs, string format, string unit) => mine is double a && theirs is double b
            ? (a - b >= 0 ? "+" : "−") + Math.Abs(a - b).ToString(format, C) + unit + " vs all players"
            : "";
        OwnTiles =
        [
            new("BATTLES", own.Battles.ToString("N0", C), $"{own.Wins.ToString("N0", C)} victories", null, 0, "Your Random battles in this ship."),
            new("WIN RATE", own.WinRateText, Against(own.WinRate, e?.WinRate, "0.0", " pts"), RatingBrushConverter.For(rated ? own.WinRate : null, "wr"), 0,
                "Your win rate in this ship; coloured from 10 battles."),
            new("AVG DMG", own.AvgDamageText, Against(own.AvgDamage, e?.AvgDamage, "N0", ""),
                RatingBrushConverter.For(rated && own.AvgDamage is double d && e is { AvgDamage: > 0 } ? d / e.AvgDamage * 100 : null, "dmg"), 0,
                "Your average damage in this ship, coloured against the average of all players from 10 battles."),
            new("PERSONAL RATING", own.PrText, own.AvgFrags is double fr ? $"{fr.ToString("0.00", C)} frags per battle" : "",
                RatingBrushConverter.For(rated ? own.Pr : null, "pr"), 0, "Your Personal Rating in this ship; coloured from 10 battles."),
        ];
        OwnNote = string.Join(" · ", new[]
        {
            own.LastBattle is { } last ? $"Last battle {last.ToString("d", C)}" : null,
            own.Survival is not null ? $"survived {own.SurvivalText}" : null,
            own.AvgXp is not null ? $"{own.AvgXpText} XP per battle" : null,
        }.Where(t => t is not null));
    }
}
