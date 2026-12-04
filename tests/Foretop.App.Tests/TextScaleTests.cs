using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using Foretop.App.Services;
using Foretop.App.ViewModels;
using Foretop.App.Views;

namespace Foretop.App.Tests;

/// <summary>
/// The text size of the settings reaches everything exactly once. The main window scales its content; a list that
/// opens from a control in it (a <see cref="Popup"/> in the window's tree) takes that scale with it, while a tooltip
/// and a right-click menu are windows of their own and take <c>UiScaleTransform</c>. A list that did both came out at
/// 225 % for a text size of 150 % and no longer fitted the screen.
/// </summary>
[Collection("App")]
public class TextScaleTests(AppFixture app)
{
    private const double Scale = 1.5;

    [Fact]
    public Task The_column_list_of_live_battle_has_the_text_size_of_the_window() => InWindow(
        () => new LiveBattleView { DataContext = new LiveBattleViewModel(app.Host) },
        async view =>
        {
            ((LiveBattleViewModel)view.DataContext).IsColumnPickerOpen = true;
            await Idle();
            AssertScale(OpenPopupContent(view));
        });

    [Fact]
    public Task The_ship_list_of_analytics_has_the_text_size_of_the_window() => InWindow(
        () => new PersonalAnalyticsView { DataContext = new PersonalAnalyticsViewModel(app.Host) },
        async view =>
        {
            ((PersonalAnalyticsViewModel)view.DataContext).Filters.IsShipPickerOpen = true;
            await Idle();
            AssertScale(OpenPopupContent(view));
        });

    [Fact]
    public Task The_name_suggestions_of_the_profile_search_have_the_text_size_of_the_window() => InWindow(
        () => new ProfileView { DataContext = new ProfileViewModel(app.Host) },
        async view =>
        {
            var vm = (ProfileViewModel)view.DataContext;
            vm.Suggestions.Add("Bob");
            vm.ShowSuggestions = true;
            await Idle();
            AssertScale(OpenPopupContent(view));
        });

    [Fact]
    public Task A_drop_down_list_has_the_text_size_of_the_window() => InWindow(
        () => new ComboBox { ItemsSource = new[] { "One", "Two" }, Width = 130, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top },
        async combo =>
        {
            combo.IsDropDownOpen = true;
            await Idle();
            AssertScale(OpenPopupContent(combo));
        });

    [Fact]
    public Task A_tooltip_and_a_right_click_menu_have_the_text_size_of_the_window() => InWindow(
        () => new Button { Content = "Refresh", HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top },
        async button =>
        {
            var tip = new ToolTip { Content = "Fetch fresh statistics", PlacementTarget = button, IsOpen = true };
            var menu = new ContextMenu { PlacementTarget = button };
            menu.Items.Add(new MenuItem { Header = "Copy" });
            menu.IsOpen = true;
            await Idle();
            try
            {
                AssertScale(tip);
                AssertScale(menu);
            }
            finally
            {
                tip.IsOpen = false;
                menu.IsOpen = false;
            }
        });

    /// <summary>
    /// Shows the element in a window that scales its content as the main window does, at a text size of 150 %, runs
    /// the check and puts everything back.
    /// </summary>
    private Task InWindow<T>(Func<T> create, Func<T, Task> check) where T : FrameworkElement => app.OnUi(async () =>
    {
        FontManager.ApplyScale(Scale);
        var element = create();
        var window = new Window
        {
            Content = new Grid { LayoutTransform = new ScaleTransform(Scale, Scale), Children = { element } },
            Width = 1200, Height = 700, Left = 0, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual,
            ShowInTaskbar = false, ShowActivated = false,
        };
        try
        {
            window.Show();
            await Idle();
            await check(element);
        }
        finally
        {
            window.Close();
            FontManager.ApplyScale(1.0);
        }
    });

    /// <summary>Lets bindings, layout and the opening of a popup finish.</summary>
    private static async Task Idle() => await Dispatcher.CurrentDispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);

    /// <summary>The content of the one open popup below the element.</summary>
    private static FrameworkElement OpenPopupContent(DependencyObject root)
    {
        var open = Descendants(root).OfType<Popup>().Where(p => p.IsOpen).ToList();
        return Assert.IsAssignableFrom<FrameworkElement>(Assert.Single(open).Child);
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

    /// <summary>One unit of the element is 1.5 units of the window it is shown in: the popup's own window.</summary>
    private static void AssertScale(FrameworkElement shown)
    {
        var source = PresentationSource.FromVisual(shown);
        Assert.NotNull(source); // it is open
        var toRoot = shown.TransformToAncestor(source.RootVisual);
        var size = toRoot.Transform(new Point(1, 1)) - toRoot.Transform(new Point(0, 0));
        Assert.Equal(Scale, size.X, 3);
        Assert.Equal(Scale, size.Y, 3);
    }
}
