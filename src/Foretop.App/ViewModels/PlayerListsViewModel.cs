using System.Globalization;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Foretop.App.Services;
using Foretop.Core.Api;
using Foretop.Core.Data;
using Microsoft.Extensions.Logging;

namespace Foretop.App.ViewModels;

/// <summary>
/// What Player Profiles shows while no profile is open: your own account, your favourite players and the profiles
/// viewed last. Favourites stay until you take them off; the viewed profiles stay until you clear the list, and no
/// longer than the privacy cleanup keeps other players (<see cref="PrivacyCleanup.RetentionDays"/> days).
/// </summary>
public sealed partial class PlayerListsViewModel : ObservableObject
{
    private readonly AppHost _host;
    private readonly Dispatcher _ui = Dispatcher.CurrentDispatcher;
    private List<ListedPlayerRow> _viewed = [];

    public PlayerListsViewModel(AppHost host)
    {
        _host = host;
        _host.PlayerLists.Changed += () => _ui.BeginInvoke(Reload);
        _host.Settings.Changed += _ => _ui.BeginInvoke(Reload); // another nickname or server: another own account
    }

    /// <summary>Open this player's profile (name, server).</summary>
    public event Action<string, Region>? ProfileRequested;

    /// <summary>Asks before the list of viewed profiles is cleared (yes/no, No by default); tests answer in its place.</summary>
    internal Func<string, bool> Confirm { get; set; } = text =>
        Views.MessageDialog.Show(text, "Clear the list?", System.Windows.MessageBoxButton.YesNo, System.Windows.MessageBoxImage.Question,
            System.Windows.MessageBoxResult.No) == System.Windows.MessageBoxResult.Yes;

    // ------------------------------------------------------------------ your account

    /// <summary>Your in-game name from Settings; null when none is set.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasOwnName))]
    [NotifyCanExecuteChangedFor(nameof(OpenOwnCommand))]
    private string? _ownName;

    [ObservableProperty] private string _ownServer = "";

    /// <summary>"52.4% · PR 1,480 · viewed 2 h ago" from the last time your profile was open; a hint until then.</summary>
    [ObservableProperty] private string _ownFigures = "";

    public bool HasOwnName => OwnName is not null;

    /// <summary>The name as the page shows it (a picture for others shows "You").</summary>
    public string OwnDisplayName => Anonymizer.Name(OwnName);

    [RelayCommand(CanExecute = nameof(HasOwnName))]
    private void OpenOwn()
    {
        if (_host.Settings.Current.PlayerName is { Length: > 0 } name) ProfileRequested?.Invoke(name.Trim(), _host.Region);
    }

    // ------------------------------------------------------------------ favourites, recently viewed

    public PagedList<ListedPlayerRow> Favourites { get; } = new();
    public PagedList<ListedPlayerRow> Viewed { get; } = new();

    public bool HasFavourites => Favourites.Count > 0;
    public bool HasViewed => _viewed.Count > 0;

    /// <summary>"48 profiles".</summary>
    [ObservableProperty] private string _viewedCountText = "";

    /// <summary>Reads the lists again; the pages in view stay.</summary>
    public void Reload()
    {
        try
        {
            var lists = _host.PlayerLists;
            var now = DateTimeOffset.UtcNow;
            var favourites = lists.Favourites();
            var viewed = lists.Viewed();
            bool IsFavourite(ListedPlayer p) => favourites.Any(f => f.Is(p.Region, p.Name));

            Favourites.Set(favourites.Select(p => new ListedPlayerRow(p, true, now)).ToList(), firstPage: false);
            _viewed = viewed.Select(p => new ListedPlayerRow(p, IsFavourite(p), now)).ToList();
            ShowViewed(firstPage: false);
            ViewedCountText = _viewed.Count == 1 ? "1 profile" : $"{_viewed.Count.ToString("N0", CultureInfo.CurrentCulture)} profiles";

            var name = _host.Settings.Current.PlayerName?.Trim();
            OwnName = string.IsNullOrEmpty(name) ? null : name;
            OwnServer = Regions.Short(_host.Region);
            OnPropertyChanged(nameof(OwnDisplayName));
            var own = OwnName is null ? null : viewed.Concat(favourites).FirstOrDefault(p => p.Is(_host.Region, OwnName));
            OwnFigures = OwnName is null ? "Enter your in-game name in Settings to open your own profile from here."
                : own is null ? "Open your profile once and its figures are shown here."
                : new ListedPlayerRow(own, false, now) is var row ? $"{row.Figures} · viewed {row.AtText}" : "";
        }
        catch (Microsoft.Data.Sqlite.SqliteException ex)
        {
            _host.Log.LogWarning(ex, "Favourites and viewed profiles not read");
        }
        OnPropertyChanged(nameof(HasFavourites));
        OnPropertyChanged(nameof(HasViewed));
        ClearViewedCommand.NotifyCanExecuteChanged();
    }

    // The viewed profiles can be sorted by their columns; the last one viewed is first until then.
    public string SortKey { get; private set; } = "At";
    public bool SortDescending { get; private set; } = true;

    /// <summary>A click on a column header: that column ascending, the same column again the other way round.</summary>
    public void SortBy(string key)
    {
        if (Sorter(key) is null) return;
        (SortKey, SortDescending) = (key, key == SortKey && !SortDescending);
        ShowViewed(firstPage: true);
    }

    private static Func<ListedPlayerRow, IComparable?>? Sorter(string key) => key switch
    {
        "At" => r => r.At,
        "Name" => r => r.Player.Name,
        "Server" => r => r.Server,
        "Battles" => r => r.Battles,
        "WinRate" => r => r.WinRate,
        "Pr" => r => r.Pr,
        _ => null,
    };

    private void ShowViewed(bool firstPage) =>
        Viewed.Set(RowSort.By(_viewed, Sorter(SortKey) ?? Sorter("At")!, SortDescending, newestFirst: r => r.At), firstPage);

    [RelayCommand]
    private void Open(ListedPlayerRow? row)
    {
        if (row is not null) ProfileRequested?.Invoke(row.Player.Name, row.Player.Region);
    }

    /// <summary>The star of a row: onto the favourites, or off them.</summary>
    [RelayCommand]
    private void ToggleFavourite(ListedPlayerRow? row)
    {
        if (row is null) return;
        _host.PlayerLists.SetFavourite(row.Player with { At = DateTimeOffset.UtcNow }, !row.IsFavourite);
    }

    [RelayCommand(CanExecute = nameof(HasViewed))]
    private void ClearViewed()
    {
        if (!Confirm("Clear the list of recently viewed profiles?\n\nYour favourites stay. The players' statistics that Foretop has stored are not touched.")) return;
        _host.PlayerLists.ClearViewed();
    }
}
