using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Immutable;

namespace Darwinbots.Desktop.Views;

internal static class FieldLab
{
    internal static readonly IBrush Water = new ImmutableSolidColorBrush(0xff081d20);
    internal static readonly IBrush Paper = new ImmutableSolidColorBrush(0xff102e30);
    internal static readonly IBrush Edge = new ImmutableSolidColorBrush(0xff30544f);
    internal static readonly IBrush Title = new ImmutableSolidColorBrush(0xfff4f5e9);
    internal static readonly IBrush Hint = new ImmutableSolidColorBrush(0xffb3d2c8);
    internal static readonly IBrush Mint = new ImmutableSolidColorBrush(0xffa1edbd);
    internal static readonly IBrush Jade = new ImmutableSolidColorBrush(0xff23534a);

    internal static Border Header(Window owner, string name, string description, Control? controls = null)
    {
        owner.Title = name;
        owner.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        owner.Background = Water;
        owner.Foreground = Title;
        var close = new Button
        {
            Name = "BackToPond", Content = "Back to pond", IsCancel = true,
            Foreground = Mint, Background = Jade, BorderBrush = Edge, VerticalAlignment = VerticalAlignment.Center,
        };
        close.Click += (_, _) => owner.Close();
        var heading = new StackPanel
        {
            Spacing = 4,
            Children =
            {
                new TextBlock { Text = name, FontFamily = DesktopFonts.Document, FontSize = 24, Foreground = Title },
                new TextBlock { Text = description, TextWrapping = TextWrapping.Wrap, FontSize = 13, Foreground = Hint },
            },
        };
        Grid.SetColumn(close, 1);
        var content = new StackPanel
        {
            Spacing = 12, Children = { new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 14, Children = { heading, close } } },
        };
        if (controls is not null) content.Children.Add(controls);
        return new Border
        {
            Background = Paper, BorderBrush = Edge, BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(18, 12), Child = content,
        };
    }
}
