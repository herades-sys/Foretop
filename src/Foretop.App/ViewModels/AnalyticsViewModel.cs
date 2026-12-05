using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Foretop.App.ViewModels;

public enum AnalyticsTab
{
    Personal,
    Recorded,
    Comparison,
}

/// <summary>The tabs of the Analytics page as the tab line shows them: your own results in three tabs, then the others.</summary>
public enum AnalyticsArea
{
    Performance,
    Ships,
    Tiers,
    Overview,
    Comparison,
}

/// <summary>
/// Analytics page: your own results ("My performance", "My ships", "My tiers"), "Battle overview" (who you met in the
/// recorded battles) and "Player comparison" (up to five players side by side).
/// </summary>
public sealed partial class AnalyticsViewModel : ObservableObject
{
    public AnalyticsViewModel(PersonalAnalyticsViewModel personal, StatisticsViewModel recorded, PlayerComparisonViewModel comparison)
    {
        Personal = personal;
        Recorded = recorded;
        Comparison = comparison;
        personal.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(PersonalAnalyticsViewModel.Section)) OnPropertyChanged(nameof(Area));
            if (e.PropertyName == nameof(PersonalAnalyticsViewModel.SummaryText)) OnPropertyChanged(nameof(Subtitle));
        };
        recorded.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(StatisticsViewModel.Subtitle)) OnPropertyChanged(nameof(Subtitle));
        };
    }

    public PersonalAnalyticsViewModel Personal { get; }
    public StatisticsViewModel Recorded { get; }
    public PlayerComparisonViewModel Comparison { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Current), nameof(ShowRecorded), nameof(Area), nameof(CanReload), nameof(Subtitle), nameof(TabNote))]
    [NotifyCanExecuteChangedFor(nameof(ReloadCommand))]
    private AnalyticsTab _tab;

    /// <summary>The tab "Recorded battles" is on screen; setting it leads there, or back to "My performance".</summary>
    public bool ShowRecorded
    {
        get => Tab == AnalyticsTab.Recorded;
        set => Tab = value ? AnalyticsTab.Recorded : AnalyticsTab.Personal;
    }

    /// <summary>The tab of the tab line: for your own results also which of their three tabs.</summary>
    public AnalyticsArea Area
    {
        get => Tab switch
        {
            AnalyticsTab.Recorded => AnalyticsArea.Overview,
            AnalyticsTab.Comparison => AnalyticsArea.Comparison,
            _ => Personal.Section switch
            {
                AnalyticsSection.Ships => AnalyticsArea.Ships,
                AnalyticsSection.Tiers => AnalyticsArea.Tiers,
                _ => AnalyticsArea.Performance,
            },
        };
        set
        {
            switch (value)
            {
                case AnalyticsArea.Overview: Tab = AnalyticsTab.Recorded; break;
                case AnalyticsArea.Comparison: Tab = AnalyticsTab.Comparison; break;
                default:
                    Personal.Section = value switch
                    {
                        AnalyticsArea.Ships => AnalyticsSection.Ships,
                        AnalyticsArea.Tiers => AnalyticsSection.Tiers,
                        _ => AnalyticsSection.Performance,
                    };
                    Tab = AnalyticsTab.Personal;
                    break;
            }
            OnPropertyChanged();
        }
    }

    public object Current => Tab switch
    {
        AnalyticsTab.Recorded => Recorded,
        AnalyticsTab.Comparison => Comparison,
        _ => Personal,
    };

    /// <summary>The line beside the page's name: how much the tab on screen covers.</summary>
    public string Subtitle => Tab switch
    {
        AnalyticsTab.Recorded => Recorded.Subtitle,
        AnalyticsTab.Comparison => "",
        _ => Personal.SummaryText,
    };

    /// <summary>Where the figures of the tab on screen come from (right of the tabs, where there is room).</summary>
    public string TabNote => Tab switch
    {
        AnalyticsTab.Recorded => "From the battles Foretop recorded",
        AnalyticsTab.Comparison => "Up to five players side by side",
        _ => "Your own results: recorded battles or the whole account",
    };

    /// <summary>The tab on screen can be read again (the comparison asks for each player itself).</summary>
    public bool CanReload => Tab != AnalyticsTab.Comparison;

    [RelayCommand(CanExecute = nameof(CanReload))]
    private async Task Reload()
    {
        if (Tab == AnalyticsTab.Recorded) await Recorded.ReloadCommand.ExecuteAsync(null);
        else if (Tab == AnalyticsTab.Personal) await Personal.ReloadCommand.ExecuteAsync(null);
    }

    partial void OnTabChanged(AnalyticsTab value) => _ = EnsureLoadedAsync();

    public async Task EnsureLoadedAsync()
    {
        if (Tab == AnalyticsTab.Recorded) await Recorded.EnsureLoadedAsync();
        else if (Tab == AnalyticsTab.Personal) await Personal.EnsureLoadedAsync();
    }
}
