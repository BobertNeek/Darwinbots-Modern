using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace Darwinbots.Desktop.Views;

internal enum LiveQuitChoice { Cancel, SaveSettings, KeepSettings }
internal enum RestartQuitChoice { Cancel, Stop, Keep }

internal sealed class RestartQuitWindow : Window
{
    public RestartQuitWindow()
    {
        Title = "Darwinbots";
        Width = 460;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = new SolidColorBrush(Color.Parse("#2C343A"));

        var question = new TextBlock
        {
            Text = "Stop the current restart mode before quitting? Press Cancel to return to the pond.",
            TextWrapping = TextWrapping.Wrap,
            FontSize = 13,
            LineHeight = 19,
            Foreground = new SolidColorBrush(Color.Parse("#E8F0F4")),
        };
        var cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 86 };
        var no = new Button { Content = "No", MinWidth = 86 };
        var yes = new Button
        {
            Content = "Yes",
            IsDefault = true,
            MinWidth = 86,
            Background = new SolidColorBrush(Color.Parse("#46966F")),
            BorderBrush = new SolidColorBrush(Color.Parse("#69BA92")),
            Foreground = new SolidColorBrush(Color.Parse("#F5FAF7")),
            FontWeight = FontWeight.SemiBold,
        };
        yes.Click += (_, _) => Close(RestartQuitChoice.Stop);
        no.Click += (_, _) => Close(RestartQuitChoice.Keep);
        cancel.Click += (_, _) => Close(RestartQuitChoice.Cancel);
        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 8,
            Children = { cancel, no, yes },
        };
        Content = new StackPanel { Margin = new Thickness(24), Spacing = 20, Children = { question, actions } };
    }
}

public sealed class LiveQuitSettingsWindow : Window
{
    public LiveQuitSettingsWindow(bool hasLastExitSettings)
    {
        Title = "Quit Darwinbots";
        Width = 540;
        MinWidth = 500;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = new SolidColorBrush(Color.Parse("#2C343A"));

        var heading = new TextBlock
        {
            Text = "Quit Darwinbots Modern?",
            FontFamily = DesktopFonts.Heading,
            FontSize = 19,
            FontWeight = FontWeight.Bold,
            Foreground = new SolidColorBrush(Color.Parse("#F1F6F8")),
        };
        var worldSaveHelp = new TextBlock
        {
            Text = hasLastExitSettings
                ? "Your live pond will auto-save for File → Resume Last Simulation. Choose whether to also update your default startup settings."
                : "Your live pond will auto-save so you can continue anytime from File → Resume Last Simulation.",
            TextWrapping = TextWrapping.Wrap,
            FontSize = 12.5,
            LineHeight = 19,
            Foreground = new SolidColorBrush(Color.Parse("#BDCAD2")),
        };

        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 10,
            Margin = new Thickness(0, 6, 0, 0),
        };

        var cancel = new Button
        {
            Content = "Cancel",
            IsCancel = true,
            MinWidth = 88,
            HorizontalContentAlignment = HorizontalAlignment.Center,
        };
        cancel.Click += (_, _) => Close(LiveQuitChoice.Cancel);
        actions.Children.Add(cancel);

        if (hasLastExitSettings)
        {
            var keepOld = new Button
            {
                Content = "Quit (Keep Defaults)",
                MinWidth = 152,
                HorizontalContentAlignment = HorizontalAlignment.Center,
            };
            keepOld.Click += (_, _) => Close(LiveQuitChoice.KeepSettings);
            actions.Children.Add(keepOld);
        }

        var quitPrimary = new Button
        {
            Content = hasLastExitSettings ? "Save & Quit" : "Quit",
            IsDefault = true,
            MinWidth = 112,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            Background = new SolidColorBrush(Color.Parse("#46966F")),
            BorderBrush = new SolidColorBrush(Color.Parse("#69BA92")),
            Foreground = new SolidColorBrush(Color.Parse("#F5FAF7")),
            FontWeight = FontWeight.SemiBold,
        };
        quitPrimary.Click += (_, _) => Close(LiveQuitChoice.SaveSettings);
        actions.Children.Add(quitPrimary);

        Content = new StackPanel
        {
            Margin = new Thickness(24),
            Spacing = 12,
            Children = { heading, worldSaveHelp, actions },
        };
    }
}
