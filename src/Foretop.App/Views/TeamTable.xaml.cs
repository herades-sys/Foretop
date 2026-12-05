using System.Collections;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Foretop.App.Services;
using Foretop.App.ViewModels;

namespace Foretop.App.Views;

/// <summary>
/// One team of Live Battle. A cell holds up to two lines per player: in this ship, and the account (the whole account,
/// or with a statistics filter set its ships of that filter). The enemy table is the mirror image of the friendly one, so the two teams face
/// each other across the middle of the page. Widths, hidden columns and the row height come from the
/// <see cref="ColumnFitGroup"/> both tables share.
/// </summary>
public partial class TeamTable : UserControl
{
    /// <summary>The team's name for screen readers.</summary>
    public static readonly DependencyProperty HeaderProperty =
        DependencyProperty.Register(nameof(Header), typeof(string), typeof(TeamTable), new PropertyMetadata(""));

    public static readonly DependencyProperty RowsProperty =
        DependencyProperty.Register(nameof(Rows), typeof(IEnumerable), typeof(TeamTable));

    public static readonly DependencyProperty CompactProperty = Setting(nameof(Compact), false);
    public static readonly DependencyProperty ShowRecentProperty = Setting(nameof(ShowRecent), true);

    /// <summary>The KARMA column (WoWS Karma); off when the lookup is turned off in Settings.</summary>
    public static readonly DependencyProperty ShowKarmaProperty = Setting(nameof(ShowKarma), true);

    /// <summary>Random-battle statistics shown: PR exists only there, so other game modes leave the column out.</summary>
    public static readonly DependencyProperty RandomStatsProperty = Setting(nameof(RandomStats), true);

    /// <summary>The line "in this ship" of every cell (Live Battle → Columns).</summary>
    public static readonly DependencyProperty ShipLineProperty = Setting(nameof(ShipLine), true);

    /// <summary>The line "whole account" of every cell (Live Battle → Columns).</summary>
    public static readonly DependencyProperty AccountLineProperty = Setting(nameof(AccountLine), true);

    /// <summary>The user's choice "Whole account first" (Live Battle → Columns); see <see cref="AccountOnTop"/>.</summary>
    public static readonly DependencyProperty AccountFirstProperty = Setting(nameof(AccountFirst), false);

    /// <summary>
    /// Both lines are shown and the account line is the first: it stands on top at full size and the ship line is
    /// the small one below. Set by the table itself; with one line only, the order has nothing to decide.
    /// </summary>
    public static readonly DependencyProperty AccountOnTopProperty =
        DependencyProperty.Register(nameof(AccountOnTop), typeof(bool), typeof(TeamTable), new PropertyMetadata(false));

    /// <summary>Headers of the statistics columns the user turned off (Live Battle → Columns).</summary>
    public static readonly DependencyProperty HiddenColumnsProperty =
        DependencyProperty.Register(nameof(HiddenColumns), typeof(IEnumerable<string>), typeof(TeamTable),
            new PropertyMetadata(null, (d, _) => ((TeamTable)d).Apply()));

    /// <summary>The enemy table: columns in the opposite order, names at the outer edge, values aligned left.</summary>
    public static readonly DependencyProperty MirroredProperty =
        DependencyProperty.Register(nameof(Mirrored), typeof(bool), typeof(TeamTable),
            new PropertyMetadata(false, (d, _) => ((TeamTable)d).OrderColumns()));

    /// <summary>Label of the account line: "ACCT", or the statistics filter ("X+") while one is set.</summary>
    public static readonly DependencyProperty AccountLabelProperty =
        DependencyProperty.Register(nameof(AccountLabel), typeof(string), typeof(TeamTable), new PropertyMetadata("ACCT"));

    /// <summary>What the lines are, as the tooltip of their labels.</summary>
    public static readonly DependencyProperty LinesTipProperty =
        DependencyProperty.Register(nameof(LinesTip), typeof(string), typeof(TeamTable), new PropertyMetadata(null));

    /// <summary>The ship stands under the player's name: the ship column had no room. Set by the table itself.</summary>
    public static readonly DependencyProperty StackShipProperty =
        DependencyProperty.Register(nameof(StackShip), typeof(bool), typeof(TeamTable), new PropertyMetadata(false));

    /// <summary>Tables sharing column widths and row height (both teams); see <see cref="ColumnFitGroup"/>.</summary>
    public static readonly DependencyProperty FitGroupProperty =
        DependencyProperty.Register(nameof(FitGroup), typeof(ColumnFitGroup), typeof(TeamTable), new PropertyMetadata(null));

    public string Header { get => (string)GetValue(HeaderProperty); set => SetValue(HeaderProperty, value); }
    public IEnumerable? Rows { get => (IEnumerable?)GetValue(RowsProperty); set => SetValue(RowsProperty, value); }
    public bool Compact { get => (bool)GetValue(CompactProperty); set => SetValue(CompactProperty, value); }
    public bool ShowRecent { get => (bool)GetValue(ShowRecentProperty); set => SetValue(ShowRecentProperty, value); }
    public bool ShowKarma { get => (bool)GetValue(ShowKarmaProperty); set => SetValue(ShowKarmaProperty, value); }
    public bool RandomStats { get => (bool)GetValue(RandomStatsProperty); set => SetValue(RandomStatsProperty, value); }
    public bool ShipLine { get => (bool)GetValue(ShipLineProperty); set => SetValue(ShipLineProperty, value); }
    public bool AccountLine { get => (bool)GetValue(AccountLineProperty); set => SetValue(AccountLineProperty, value); }
    public bool AccountFirst { get => (bool)GetValue(AccountFirstProperty); set => SetValue(AccountFirstProperty, value); }
    public bool AccountOnTop { get => (bool)GetValue(AccountOnTopProperty); private set => SetValue(AccountOnTopProperty, value); }
    public IEnumerable<string>? HiddenColumns { get => (IEnumerable<string>?)GetValue(HiddenColumnsProperty); set => SetValue(HiddenColumnsProperty, value); }
    public bool Mirrored { get => (bool)GetValue(MirroredProperty); set => SetValue(MirroredProperty, value); }
    public string AccountLabel { get => (string)GetValue(AccountLabelProperty); set => SetValue(AccountLabelProperty, value); }
    public string? LinesTip { get => (string?)GetValue(LinesTipProperty); set => SetValue(LinesTipProperty, value); }
    public bool StackShip { get => (bool)GetValue(StackShipProperty); private set => SetValue(StackShipProperty, value); }
    public ColumnFitGroup? FitGroup { get => (ColumnFitGroup?)GetValue(FitGroupProperty); set => SetValue(FitGroupProperty, value); }

    private static DependencyProperty Setting(string name, bool value) =>
        DependencyProperty.Register(name, typeof(bool), typeof(TeamTable), new PropertyMetadata(value, (d, _) => ((TeamTable)d).Apply()));

    private readonly HashSet<INotifyPropertyChanged> _watched = [];

    public TeamTable()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            Vm?.ReapplySort();
            OrderColumns();
            if (FitGroup is { } g)
            {
                g.HiddenChanged += OnFitChanged;
                g.Add(Grid);
            }
            Apply();
            OnFitChanged();
            FontManager.Changed += RequestFit;
        };
        Unloaded += (_, _) =>
        {
            if (FitGroup is { } g)
            {
                g.HiddenChanged -= OnFitChanged;
                g.Remove(Grid);
            }
            FontManager.Changed -= RequestFit;
            foreach (var w in _watched) w.PropertyChanged -= OnRowChanged;
            _watched.Clear();
        };
        // The width decides the columns, the height the rows. A table that was out of view (Comparison) is fitted
        // again when it comes back: the window may have changed meanwhile.
        Grid.SizeChanged += (_, _) => RequestFit();
        Grid.IsVisibleChanged += (_, _) => RequestFit();
    }

    private void RequestFit() => FitGroup?.Request();

    // Names, clan tags, ships and values arrive after the row is shown: fit the columns again when a row changes.
    private void OnLoadingRow(object? sender, DataGridRowEventArgs e)
    {
        if (e.Row.DataContext is INotifyPropertyChanged n && _watched.Add(n)) n.PropertyChanged += OnRowChanged;
        RequestFit();
    }

    private void OnUnloadingRow(object? sender, DataGridRowEventArgs e)
    {
        if (e.Row.DataContext is INotifyPropertyChanged n && _watched.Remove(n)) n.PropertyChanged -= OnRowChanged;
        RequestFit(); // fewer rows: the others may get higher
    }

    private void OnRowChanged(object? sender, PropertyChangedEventArgs e) => RequestFit();

    /// <summary>The statistics columns by the key of the column list (their header).</summary>
    private IEnumerable<(string Key, DataGridColumn Column)> StatColumns =>
    [
        ("BATTLES", BattlesColumn), ("WR", WinRateColumn), ("DMG", DamageColumn), ("XP", XpColumn),
        ("PR", PrColumn), ("KARMA", KarmaColumn), ("7 DAYS", RecentColumn),
    ];

    /// <summary>How many lines a cell shows: in this ship, the account, or both.</summary>
    private int LinesWanted => Math.Max(1, (ShipLine ? 1 : 0) + (AccountLine ? 1 : 0));

    /// <summary>Lines a row must hold: those of the values, and two where the ship stands under the player's name.</summary>
    private int RowLines => Math.Max(LinesWanted, StackShip ? 2 : 1);

    /// <summary>
    /// The view and the user's choice decide which columns and lines exist; the fit group decides which columns have
    /// room and how high the rows are.
    /// </summary>
    private void Apply()
    {
        if (!IsInitialized) return;
        var off = new HashSet<string>(HiddenColumns ?? [], StringComparer.OrdinalIgnoreCase);
        foreach (var (key, column) in StatColumns)
        {
            var on = !off.Contains(key);
            if (column == XpColumn) on &= !Compact;
            else if (column == RecentColumn) on &= !Compact && ShowRecent;
            else if (column == KarmaColumn) on &= ShowKarma;
            else if (column == PrColumn) on &= RandomStats;
            Enable(column, on);
        }
        Enable(LabelColumn, LinesWanted > 1);
        AccountOnTop = AccountFirst && ShipLine && AccountLine;
        if (FitGroup is { } g)
        {
            g.Lines = RowLines;
            g.Dense = Compact;
        }
        else
        {
            Grid.RowHeight = Core.Layout.RowLayout.Min(RowLines); // on its own (no group): as low as the lines allow
        }
        RequestFit();
    }

    private static void Enable(DataGridColumn column, bool on)
    {
        if (ColumnFit.GetEnabled(column) == on) return; // an enabled column's visibility is the fit group's to decide
        ColumnFit.SetEnabled(column, on);
        column.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>The fit group decided again: where the ship is shown and what was left out.</summary>
    private void OnFitChanged()
    {
        var stack = ShipColumn.Visibility != Visibility.Visible;
        if (stack != StackShip)
        {
            StackShip = stack;
            PlayerColumn.Header = stack ? "PLAYER · SHIP" : "PLAYER";
            Apply(); // the player column now needs the width of the longer of its two lines, and a row the height of both
        }
        // The ship is not lost when its column goes: only statistics count as left out.
        if (!Mirrored) Vm?.SetColumnsLeftOut((FitGroup?.Hidden ?? []).Where(h => h != (string)ShipColumn.Header).ToList());
    }

    /// <summary>The friendly table in the order of its columns; the enemy table the other way round.</summary>
    private void OrderColumns()
    {
        var n = Grid.Columns.Count;
        for (var position = 0; position < n; position++)
            Grid.Columns[Mirrored ? n - 1 - position : position].DisplayIndex = position;
    }

    private LiveBattleViewModel? Vm => DataContext as LiveBattleViewModel;

    private PlayerRowViewModel? RowFrom(object sender) =>
        (sender as FrameworkElement)?.DataContext as PlayerRowViewModel ?? Grid.SelectedItem as PlayerRowViewModel;

    private void OnRowDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (Grid.SelectedItem is PlayerRowViewModel row) Vm?.OpenProfileCommand.Execute(row);
    }

    private void OnOpenProfile(object sender, RoutedEventArgs e) => Vm?.OpenProfileCommand.Execute(RowFrom(sender));

    private void OnOpenOfficial(object sender, RoutedEventArgs e) => Vm?.OpenOfficialProfileCommand.Execute(RowFrom(sender));

    private void OnOpenNumbers(object sender, RoutedEventArgs e) => Vm?.OpenWowsNumbersCommand.Execute(RowFrom(sender));

    private void OnOpenKarma(object sender, RoutedEventArgs e) => Vm?.OpenWowsKarmaCommand.Execute(RowFrom(sender));

    private void OnOpenClan(object sender, RoutedEventArgs e) => Vm?.OpenClanCommand.Execute(RowFrom(sender));

    private void OnRetry(object sender, RoutedEventArgs e) => Vm?.RetryPlayerCommand.Execute(RowFrom(sender));

    // ---- the selected player, shared by both team tables: the card beside them is about that one

    public static readonly DependencyProperty SelectedPlayerProperty =
        DependencyProperty.Register(nameof(SelectedPlayer), typeof(PlayerRowViewModel), typeof(TeamTable),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, (d, e) => ((TeamTable)d).ShowSelected(e.NewValue as PlayerRowViewModel)));

    /// <summary>The player selected on the page. A row of the other team: this table shows no selection.</summary>
    public PlayerRowViewModel? SelectedPlayer
    {
        get => (PlayerRowViewModel?)GetValue(SelectedPlayerProperty);
        set => SetValue(SelectedPlayerProperty, value);
    }

    private bool _showingSelected;

    private void ShowSelected(PlayerRowViewModel? row)
    {
        if (ReferenceEquals(Grid.SelectedItem, row)) return;
        _showingSelected = true;
        try
        {
            if (row is not null && Grid.Items.Contains(row)) Grid.SelectedItem = row;
            else Grid.UnselectAll();
        }
        finally
        {
            _showingSelected = false;
        }
    }

    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_showingSelected || !ReferenceEquals(e.OriginalSource, Grid)) return;
        if (Grid.SelectedItem is PlayerRowViewModel row) SetCurrentValue(SelectedPlayerProperty, row);
        // The selection was taken away here (Ctrl+click, or the row was filtered out): the card goes with it.
        else if (SelectedPlayer is { } selected && e.RemovedItems.Contains(selected)) SetCurrentValue(SelectedPlayerProperty, null);
    }

    private void OnCopyName(object sender, RoutedEventArgs e)
    {
        if (RowFrom(sender) is { } row) Clipboard.SetText(row.Name);
    }
}
