using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Foretop.App.Services;
using Foretop.App.ViewModels;
using Foretop.App.Views;

namespace Foretop.App.Tests;

/// <summary>
/// The Settings page in sections: which sections there are, the one it opens on, the account name in pictures taken
/// with --anonymize, and the page at the window sizes (the section list folding into a choice, sections turning
/// pages instead of scrolling).
/// </summary>
[Collection("App")]
public class SettingsSectionsTests(AppFixture app)
{
    /// <summary>Runs the work with the application ID given (null: none), and puts the settings back afterwards.</summary>
    private async Task WithApplicationId(string? id, Func<Task> work)
    {
        var before = app.Host.Settings.Clone();
        try
        {
            var s = app.Host.Settings.Clone();
            app.Host.Settings.SetApplicationId(s, id);
            app.Host.Settings.TrySave(s);
            await work();
        }
        finally
        {
            app.Host.Settings.TrySave(before);
        }
    }

    [Fact]
    public Task Every_section_is_listed_once_and_the_head_follows_the_choice() => app.OnUi(() =>
    {
        var vm = new SettingsViewModel(app.Host);
        Assert.Equal(Enum.GetValues<SettingsSection>(), vm.Sections.Select(s => s.Value));
        Assert.All(vm.Sections, s => Assert.False(string.IsNullOrWhiteSpace(s.Label + s.Note)));
        Assert.Equal("Detection check", vm.Sections.Single(s => s.Value == SettingsSection.Detection).ToString());

        var changed = new List<string?>();
        vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        vm.Section = SettingsSection.Data;
        Assert.Equal(("DATA", "Cache, stored data and privacy"), (vm.SectionTitle, vm.SectionNote));
        Assert.Contains(nameof(SettingsViewModel.SectionTitle), changed);
        Assert.Contains(nameof(SettingsViewModel.SectionNote), changed);
        vm.Section = SettingsSection.Api;
        Assert.Equal("API", vm.SectionTitle);
    });

    [Fact]
    public Task Without_an_application_id_Settings_opens_on_the_API_section() => app.OnUi(async () =>
    {
        await WithApplicationId(null, () =>
        {
            var vm = new SettingsViewModel(app.Host);
            Assert.True(vm.IsEditingApplicationId);
            Assert.Equal(SettingsSection.Api, vm.Section);
            return Task.CompletedTask;
        });
        await WithApplicationId("test-application-id", () =>
        {
            var vm = new SettingsViewModel(app.Host);
            Assert.False(vm.IsEditingApplicationId);
            Assert.Equal(SettingsSection.General, vm.Section);
            return Task.CompletedTask;
        });
    });

    [Fact]
    public Task A_picture_taken_with_anonymize_shows_the_account_as_You() => app.OnUi(() =>
    {
        var (enabled, self) = (Anonymizer.Enabled, Anonymizer.Self);
        try
        {
            var vm = new SettingsViewModel(app.Host) { PlayerName = "Somebody" };
            Anonymizer.Enabled = false;
            Assert.False(vm.HidesAccountName);
            Assert.Equal("Somebody", vm.AccountNameShown);

            Anonymizer.Enabled = true;
            Anonymizer.Self = "Somebody";
            Assert.True(vm.HidesAccountName);
            Assert.Equal("You", vm.AccountNameShown);
            var told = false;
            vm.PropertyChanged += (_, e) => told |= e.PropertyName == nameof(SettingsViewModel.AccountNameShown);
            vm.PlayerName = "Someone else";
            Assert.True(told);
            Assert.StartsWith("Player ", vm.AccountNameShown);
        }
        finally
        {
            (Anonymizer.Enabled, Anonymizer.Self) = (enabled, self);
        }
    });

    [Fact]
    public Task The_page_folds_its_section_list_and_turns_pages_instead_of_scrolling() => app.OnUi(async () =>
    {
        var vm = new SettingsViewModel(app.Host) { Section = SettingsSection.General };
        var view = new SettingsView { DataContext = vm };

        // The window Foretop opens with: the list at the side, every general setting on one page.
        await Shown(view, new Size(1008, 600), v =>
        {
            Assert.Equal(Visibility.Visible, Named<Border>(v, "SideCard").Visibility);
            Assert.Equal(Visibility.Collapsed, Named<ComboBox>(v, "SectionChoice").Visibility);
            Assert.False(Named<FitDeck>(v, "GeneralDeck").HasPages);
            Assert.Equal(Visibility.Collapsed, Named<ContentControl>(v, "SectionPager").Visibility);
            NoScrolling(v);
        });

        // The smallest window at a text size of 150 %: the choice in the head, the sections on pages.
        await Shown(view, new Size(480, 330), v =>
        {
            Assert.Equal(Visibility.Collapsed, Named<Border>(v, "SideCard").Visibility);
            Assert.Equal(Visibility.Visible, Named<ComboBox>(v, "SectionChoice").Visibility);
            var deck = Named<FitDeck>(v, "GeneralDeck");
            Assert.True(deck.HasPages);
            Assert.Equal(Visibility.Visible, Named<ContentControl>(v, "SectionPager").Visibility);
            Assert.Equal($"1 / {deck.PageCount}", Named<TextBlock>(v, "SectionPageText").Text);

            // Every page can be reached, and each setting is on one of them.
            var seen = new HashSet<UIElement>();
            for (var page = 0; page < deck.PageCount; page++)
            {
                deck.Page = page;
                deck.UpdateLayout();
                foreach (UIElement child in deck.Children)
                    if (child.Visibility == Visibility.Visible) seen.Add(child);
            }
            Assert.Equal(deck.Children.Count, seen.Count);
            NoScrolling(v);
        });

        // Page Down turns the pages of the section on screen; the pager in the head belongs to it.
        vm.Section = SettingsSection.Data;
        await Shown(view, new Size(480, 330), v =>
        {
            var deck = Named<FitDeck>(v, "DataDeck");
            Assert.True(deck.HasPages);
            deck.Page = 0;
            deck.UpdateLayout();
            var key = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(v)!, 0, Key.PageDown) { RoutedEvent = UIElement.PreviewKeyDownEvent };
            v.RaiseEvent(key);
            Assert.True(key.Handled);
            Assert.Equal(1, deck.Page);
            var pager = Assert.IsType<PagerCommands>(Named<ContentControl>(v, "SectionPager").Content);
            Assert.Same(deck.NextCommand, pager.NextCommand);
            Assert.Equal("Sections", Assert.IsType<Grid>(LogicalTreeHelper.GetParent(deck)).Name); // the deck stays in its section
        });
    });

    private static T Named<T>(FrameworkElement view, string name) => Assert.IsType<T>(view.FindName(name));

    private static void NoScrolling(DependencyObject view) =>
        Assert.All(Descendants(view).OfType<ScrollViewer>().Where(s => s.IsVisible && s.TemplatedParent is not System.Windows.Controls.Primitives.TextBoxBase and not PasswordBox and not ComboBox),
            s => Assert.Equal((0.0, 0.0), (s.ScrollableHeight, s.ScrollableWidth)));

    private static async Task Shown<T>(T view, Size size, Action<T> check) where T : FrameworkElement
    {
        (view.Width, view.Height) = (size.Width, size.Height);
        (view.HorizontalAlignment, view.VerticalAlignment) = (HorizontalAlignment.Left, VerticalAlignment.Top);
        var window = new Window
        {
            Content = new Grid { Children = { view } },
            Width = 1100, Height = 700, Left = 0, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual,
            ShowInTaskbar = false, ShowActivated = false,
        };
        try
        {
            window.Show();
            for (var pass = 0; pass < 8; pass++) await Dispatcher.CurrentDispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            check(view);
        }
        finally
        {
            window.Content = null;
            ((Grid)view.Parent)?.Children.Remove(view);
            window.Close();
        }
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            yield return child;
            foreach (var d in Descendants(child)) yield return d;
        }
    }
}
