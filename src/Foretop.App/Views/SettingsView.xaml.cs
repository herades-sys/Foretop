using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using Foretop.App.ViewModels;

namespace Foretop.App.Views;

/// <summary>What the PagerButtons template binds to: the two arrows of a list or a deck.</summary>
public sealed record PagerCommands(ICommand NextCommand, ICommand PreviousCommand);

public partial class SettingsView : UserControl
{
    /// <summary>Below this width of the page the section list at the side folds into a choice in the head.</summary>
    internal const double NarrowWidth = 600;

    private SettingsViewModel? _followed;

    /// <summary>The panel of the detection check's list, once it has been made.</summary>
    private FitDeck? _checkDeck;

    /// <summary>The deck the pager in the head turns.</summary>
    private FitDeck? _hooked;

    public SettingsView()
    {
        InitializeComponent();
        // The ID is masked by default; the PasswordBox cannot bind, so it is synced by hand.
        DataContextChanged += (_, _) => { SyncFromViewModel(); Follow(Vm); };
        Loaded += (_, _) => { SyncFromViewModel(); Follow(Vm); };
        Unloaded += (_, _) => Follow(null);
        Body.SizeChanged += (_, _) => FitSideList();
        // The deck of the detection check is made by its list: it exists once the section has been laid out.
        Sections.LayoutUpdated += (_, _) => HookPager();
    }

    private SettingsViewModel? Vm => DataContext as SettingsViewModel;
    private bool _syncing;

    private void SyncFromViewModel()
    {
        if (Vm is null || IdBox.Password == Vm.ApplicationId) return;
        _syncing = true;
        IdBox.Password = Vm.ApplicationId;
        _syncing = false;
    }

    private void OnIdChanged(object sender, RoutedEventArgs e)
    {
        if (!_syncing && Vm is not null) Vm.ApplicationId = IdBox.Password;
    }

    private void OnIdTextLostFocus(object sender, RoutedEventArgs e) => SyncFromViewModel();

    private void Follow(SettingsViewModel? vm)
    {
        if (ReferenceEquals(_followed, vm)) return;
        if (_followed is not null) _followed.PropertyChanged -= OnVmChanged;
        _followed = vm;
        if (vm is not null) vm.PropertyChanged += OnVmChanged;
        HookPager();
    }

    private void OnVmChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SettingsViewModel.Section)) HookPager();
    }

    /// <summary>The section list at the side where the page is wide enough, else the choice in the head.</summary>
    private void FitSideList()
    {
        var narrow = Body.ActualWidth < NarrowWidth;
        SideColumn.Width = new GridLength(narrow ? 0 : 200);
        GapColumn.Width = new GridLength(narrow ? 0 : 10);
        SideCard.Visibility = narrow ? Visibility.Collapsed : Visibility.Visible;
        SectionChoice.Visibility = narrow ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>The pages of the section on screen, or null before its deck exists.</summary>
    private FitDeck? CurrentDeck => Vm?.Section switch
    {
        SettingsSection.General => GeneralDeck,
        SettingsSection.Appearance => AppearanceDeck,
        SettingsSection.Api => ApiDeck,
        SettingsSection.Interface => InterfaceDeck,
        SettingsSection.Data => DataDeck,
        SettingsSection.Detection => _checkDeck ??= FindDeck(CheckList),
        SettingsSection.About => AboutDeck,
        _ => null,
    };

    /// <summary>The arrows and "2 / 3" in the section's head belong to the deck of the section on screen.</summary>
    private void HookPager()
    {
        var deck = CurrentDeck;
        if (ReferenceEquals(_hooked, deck)) return;
        _hooked = deck;
        // The arrows get the deck's two commands, not the deck itself: as the content of the pager the deck would
        // become its logical child and leave the section it belongs to.
        SectionPager.Content = deck is null ? null : new PagerCommands(deck.NextCommand, deck.PreviousCommand);
        if (deck is null)
        {
            BindingOperations.ClearBinding(SectionPager, VisibilityProperty);
            BindingOperations.ClearBinding(SectionPageText, TextBlock.TextProperty);
            BindingOperations.ClearBinding(SectionPageText, VisibilityProperty);
            SectionPager.Visibility = SectionPageText.Visibility = Visibility.Collapsed;
            return;
        }
        var shown = (IValueConverter)FindResource("BoolVis");
        SectionPager.SetBinding(VisibilityProperty, new Binding(nameof(FitDeck.HasPages)) { Source = deck, Converter = shown });
        SectionPageText.SetBinding(VisibilityProperty, new Binding(nameof(FitDeck.HasPages)) { Source = deck, Converter = shown });
        SectionPageText.SetBinding(TextBlock.TextProperty, new Binding(nameof(FitDeck.PageText)) { Source = deck });
    }

    private static FitDeck? FindDeck(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is FitDeck deck) return deck;
            if (FindDeck(child) is { } found) return found;
        }
        return null;
    }

    /// <summary>Page Up and Page Down turn the pages of the section on screen. Text boxes, lists and sliders keep their keys.</summary>
    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.None || e.Key is not (Key.PageDown or Key.PageUp)) return;
        if (e.OriginalSource is TextBoxBase or PasswordBox or ComboBox or ComboBoxItem or Slider) return;
        if (CurrentDeck is not { } deck) return;
        var command = e.Key == Key.PageDown ? deck.NextCommand : deck.PreviousCommand;
        if (!command.CanExecute(null)) return;
        command.Execute(null);
        e.Handled = true;
    }
}
