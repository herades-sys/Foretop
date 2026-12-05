using CommunityToolkit.Mvvm.ComponentModel;

namespace Foretop.App.ViewModels;

public enum AnalyticsTab
{
    Personal,
    Recorded,
    Comparison,
}

/// <summary>
/// Analytics page: "My performance" (your own results), "Recorded battles" (who you met) and "Player comparison"
/// (up to five players side by side).
/// </summary>
public sealed partial class AnalyticsViewModel(PersonalAnalyticsViewModel personal, StatisticsViewModel recorded, PlayerComparisonViewModel comparison) : ObservableObject
{
    public PersonalAnalyticsViewModel Personal { get; } = personal;
    public StatisticsViewModel Recorded { get; } = recorded;
    public PlayerComparisonViewModel Comparison { get; } = comparison;

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Current), nameof(ShowRecorded))] private AnalyticsTab _tab;

    /// <summary>The tab "Recorded battles" is on screen; setting it leads there, or back to "My performance".</summary>
    public bool ShowRecorded
    {
        get => Tab == AnalyticsTab.Recorded;
        set => Tab = value ? AnalyticsTab.Recorded : AnalyticsTab.Personal;
    }

    public object Current => Tab switch
    {
        AnalyticsTab.Recorded => Recorded,
        AnalyticsTab.Comparison => Comparison,
        _ => Personal,
    };

    partial void OnTabChanged(AnalyticsTab value) => _ = EnsureLoadedAsync();

    public async Task EnsureLoadedAsync()
    {
        if (Tab == AnalyticsTab.Recorded) await Recorded.EnsureLoadedAsync();
        else if (Tab == AnalyticsTab.Personal) await Personal.EnsureLoadedAsync();
    }
}
