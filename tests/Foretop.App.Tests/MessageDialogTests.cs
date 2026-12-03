using System.Windows;
using Foretop.App.Views;

namespace Foretop.App.Tests;

/// <summary>The app's own message box: which buttons it has and which answer each way of leaving it gives.</summary>
[Collection("App")]
public class MessageDialogTests(AppFixture app)
{
    [Fact]
    public Task A_question_offers_yes_and_no_and_leaving_it_any_other_way_is_no() => app.OnUi(() =>
    {
        var d = new MessageDialog("Install now?", "Foretop", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);

        Assert.Equal((Visibility.Visible, Visibility.Visible, Visibility.Collapsed),
            (d.YesButton.Visibility, d.NoButton.Visibility, d.OkButton.Visibility));
        Assert.True(d.NoButton.IsDefault);   // Enter: the default answer the caller named
        Assert.True(d.NoButton.IsCancel);    // Esc: the answer that changes nothing
        Assert.False(d.YesButton.IsDefault);
        Assert.Equal(MessageBoxResult.No, d.Result); // closed without an answer
        Assert.Equal("?", d.MarkText.Text);

        d.Answer(MessageBoxResult.Yes);
        Assert.Equal(MessageBoxResult.Yes, d.Result);
    });

    [Fact]
    public Task A_question_whose_default_is_yes_takes_yes_on_enter_and_still_no_on_escape() => app.OnUi(() =>
    {
        var d = new MessageDialog("Open the folder?", "Foretop", MessageBoxButton.YesNo, MessageBoxImage.None, MessageBoxResult.Yes);

        Assert.True(d.YesButton.IsDefault);
        Assert.True(d.NoButton.IsCancel);
        Assert.Equal(Visibility.Collapsed, d.Mark.Visibility); // no kind of message given: no mark
        d.Close();
    });

    [Fact]
    public Task A_message_has_one_button_and_shows_its_text_at_the_text_size_of_the_settings() => app.OnUi(() =>
    {
        var d = new MessageDialog("Could not read the file: it is in use.", "Foretop", MessageBoxButton.OK, MessageBoxImage.Warning, MessageBoxResult.None);

        Assert.Equal((Visibility.Collapsed, Visibility.Collapsed, Visibility.Visible),
            (d.YesButton.Visibility, d.NoButton.Visibility, d.OkButton.Visibility));
        Assert.True(d.OkButton.IsDefault && d.OkButton.IsCancel);
        Assert.Equal(MessageBoxResult.OK, d.Result);
        Assert.Equal("Could not read the file: it is in use.", d.Message.Text);
        Assert.Equal("!", d.MarkText.Text);
        // The content is scaled by the same transform as the main window's lists and the startup window.
        var content = Assert.IsAssignableFrom<FrameworkElement>(d.Content);
        Assert.Same(Application.Current.FindResource("UiScaleTransform"), content.LayoutTransform);
        d.Close();
    });
}
