using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;

namespace Darwinbots.Desktop.Views;

internal enum LiveQuitChoice { Cancel, SaveSettings, KeepSettings }
internal enum RestartQuitChoice { Cancel, Stop, Keep }

internal sealed class RestartQuitWindow : Window
{
    public RestartQuitWindow()
    {
        Title = "Darwinbots";
        Width = 410;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var question = new TextBlock
        {
            Text = "Do you want to stop the current restart mode? Press Cancel to return to the program.",
            TextWrapping = Avalonia.Media.TextWrapping.Wrap,
        };
        var yes = new Button { Content = "Yes", IsDefault = true };
        var no = new Button { Content = "No" };
        var cancel = new Button { Content = "Cancel", IsCancel = true };
        yes.Click += (_, _) => Close(RestartQuitChoice.Stop);
        no.Click += (_, _) => Close(RestartQuitChoice.Keep);
        cancel.Click += (_, _) => Close(RestartQuitChoice.Cancel);
        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 8,
            Children = { yes, no, cancel },
        };
        Content = new StackPanel { Margin = new Thickness(20), Spacing = 20, Children = { question, actions } };
    }
}

internal sealed class LiveQuitSettingsWindow : Window
{
    public LiveQuitSettingsWindow(bool hasLastExitSettings)
    {
        Title = "Quit Darwinbots";
        Width = hasLastExitSettings ? 520 : 460;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var question = new TextBlock
        {
            Text = hasLastExitSettings
                ? "Save these settings for future worlds?"
                : "Quit Darwinbots?",
            TextWrapping = Avalonia.Media.TextWrapping.Wrap,
        };
        var worldSaveHelp = new TextBlock
        {
            Text = "When you quit, Darwinbots will try to save this world separately. To continue it next time, choose Resume last simulation in the File menu. This does not update your named saves.",
            TextWrapping = Avalonia.Media.TextWrapping.Wrap,
        };
        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 8,
        };
        var yes = new Button { Content = hasLastExitSettings ? "Save settings and quit" : "Quit", IsDefault = true };
        yes.Click += (_, _) => Close(LiveQuitChoice.SaveSettings);
        var no = new Button { Content = hasLastExitSettings ? "Keep old settings and quit" : "Keep playing", IsCancel = !hasLastExitSettings };
        no.Click += (_, _) => Close(hasLastExitSettings ? LiveQuitChoice.KeepSettings : LiveQuitChoice.Cancel);
        actions.Children.Add(yes);
        actions.Children.Add(no);
        if (hasLastExitSettings)
        {
            var cancel = new Button { Content = "Keep playing", IsCancel = true };
            cancel.Click += (_, _) => Close(LiveQuitChoice.Cancel);
            actions.Children.Add(cancel);
        }
        Content = new StackPanel { Margin = new Thickness(20), Spacing = 16, Children = { question, worldSaveHelp, actions } };
    }
}
