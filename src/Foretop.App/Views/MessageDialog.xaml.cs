using System.Windows;
using System.Windows.Automation;
using System.Windows.Input;

namespace Foretop.App.Views;

/// <summary>
/// A message or a yes/no question in Foretop's own look. The Windows message box keeps the system's text size and
/// colours; this one follows the theme and the text size chosen in Settings. Called like <see cref="MessageBox"/>.
/// <para>
/// Not for the two messages that report Foretop's own failure (it could not start; an error on the UI thread): those
/// stay with the Windows message box, which needs nothing of the app to be in working order.
/// </para>
/// </summary>
public partial class MessageDialog : Window
{
    internal MessageBoxResult Result { get; private set; }

    internal MessageDialog(string text, string caption, MessageBoxButton buttons, MessageBoxImage image, MessageBoxResult defaultResult)
    {
        InitializeComponent();
        Caption.Text = caption;
        Message.Text = text;
        AutomationProperties.SetName(this, caption + ": " + text);

        var (mark, brush) = image switch
        {
            MessageBoxImage.Error => ("×", "StatusRed"),
            MessageBoxImage.Warning => ("!", "StatusAmber"),
            MessageBoxImage.Question => ("?", "Accent"),
            MessageBoxImage.Information => ("i", "Accent"),
            _ => ("", ""),
        };
        MarkText.Text = mark;
        if (mark.Length == 0) Mark.Visibility = Visibility.Collapsed;
        else Mark.SetResourceReference(System.Windows.Controls.Border.BackgroundProperty, brush);

        var yesNo = buttons == MessageBoxButton.YesNo;
        YesButton.Visibility = NoButton.Visibility = yesNo ? Visibility.Visible : Visibility.Collapsed;
        OkButton.Visibility = yesNo ? Visibility.Collapsed : Visibility.Visible;
        // Enter takes the default answer; Esc and closing the window take the one that changes nothing.
        Result = yesNo ? MessageBoxResult.No : MessageBoxResult.OK;
        var preferred = !yesNo ? OkButton : defaultResult == MessageBoxResult.Yes ? YesButton : NoButton;
        preferred.IsDefault = true;
        (yesNo ? NoButton : OkButton).IsCancel = true;
        if (yesNo) preferred.SetResourceReference(StyleProperty, "AccentButton");
        Loaded += (_, _) => preferred.Focus();
    }

    /// <summary>
    /// Shows the message and waits for the answer. With buttons other than OK or Yes/No, or when the window cannot be
    /// shown (not on the UI thread, no main window yet, the app is closing), the Windows message box is used instead,
    /// so no message is ever lost.
    /// </summary>
    public static MessageBoxResult Show(string text, string caption, MessageBoxButton buttons = MessageBoxButton.OK,
        MessageBoxImage image = MessageBoxImage.None, MessageBoxResult defaultResult = MessageBoxResult.None)
    {
        // Not without a main window: the first window an application creates becomes its main window, and closing
        // that one ends the app.
        if (buttons is MessageBoxButton.OK or MessageBoxButton.YesNo && Application.Current is { MainWindow: not null } app && app.CheckAccess())
        {
            try
            {
                var dialog = new MessageDialog(text, caption, buttons, image, defaultResult);
                if (app.MainWindow is { IsLoaded: true, IsVisible: true } owner)
                {
                    dialog.Owner = owner;
                    dialog.WindowStartupLocation = WindowStartupLocation.CenterOwner;
                }
                else
                {
                    dialog.WindowStartupLocation = WindowStartupLocation.CenterScreen;
                    dialog.ShowInTaskbar = true; // nothing else of Foretop is on screen to find it by
                }
                dialog.ShowDialog();
                return dialog.Result;
            }
            catch (InvalidOperationException)
            {
                // The app is shutting down, or a window cannot be opened right now: the plain box below.
            }
        }
        return MessageBox.Show(text, caption, buttons, image, defaultResult);
    }

    internal void Answer(MessageBoxResult result)
    {
        Result = result;
        Close();
    }

    private void OnYes(object sender, RoutedEventArgs e) => Answer(MessageBoxResult.Yes);
    private void OnNo(object sender, RoutedEventArgs e) => Answer(MessageBoxResult.No);
    private void OnOk(object sender, RoutedEventArgs e) => Answer(MessageBoxResult.OK);

    private void OnMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 1 && e.ButtonState == MouseButtonState.Pressed) DragMove();
    }
}
