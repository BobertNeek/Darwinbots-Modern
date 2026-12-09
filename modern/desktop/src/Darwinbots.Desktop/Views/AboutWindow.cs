using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Darwinbots.Desktop.Controls;

namespace Darwinbots.Desktop.Views;

/// <summary>
/// Commercial indie game About screen honoring Darwinbots 2 heritage and Modern architecture.
/// </summary>
public sealed class AboutWindow : Window
{
    public AboutWindow()
    {
        Title = "About Darwinbots Modern";
        Width = 560;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = new SolidColorBrush(Color.Parse("#2C343A"));

        var close = new Button
        {
            Content = "Close",
            IsDefault = true,
            IsCancel = true,
            MinWidth = 96,
            HorizontalAlignment = HorizontalAlignment.Right,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            Background = new SolidColorBrush(Color.Parse("#46966F")),
            BorderBrush = new SolidColorBrush(Color.Parse("#69BA92")),
            Foreground = new SolidColorBrush(Color.Parse("#F5FAF7")),
            FontWeight = FontWeight.SemiBold,
        };
        close.Click += (_, _) => Close();

        var hero = new Border
        {
            Height = 96,
            BorderBrush = new SolidColorBrush(Color.Parse("#4C5D68")),
            BorderThickness = new Thickness(0, 0, 0, 1),
            Child = new Grid
            {
                Children =
                {
                    new BioLabHeroBackdrop(),
                    new StackPanel
                    {
                        VerticalAlignment = VerticalAlignment.Center,
                        Margin = new Thickness(26, 0),
                        Spacing = 4,
                        Children =
                        {
                            new TextBlock
                            {
                                Text = "ARTIFICIAL LIFE & CELLULAR EVOLUTION",
                                FontSize = 10,
                                FontWeight = FontWeight.SemiBold,
                                LetterSpacing = 1.6,
                                Foreground = new SolidColorBrush(Color.Parse("#A8C4CE")),
                            },
                            new StackPanel
                            {
                                Orientation = Orientation.Horizontal,
                                Spacing = 10,
                                VerticalAlignment = VerticalAlignment.Center,
                                Children =
                                {
                                    new TextBlock
                                    {
                                        Text = "Darwinbots Modern",
                                        FontFamily = DesktopFonts.Heading,
                                        FontSize = 24,
                                        FontWeight = FontWeight.Bold,
                                        Foreground = new SolidColorBrush(Color.Parse("#F3F7F9")),
                                    },
                                    new Border
                                    {
                                        Background = new SolidColorBrush(Color.Parse("#CC253139")),
                                        BorderBrush = new SolidColorBrush(Color.Parse("#6DC2B3")),
                                        BorderThickness = new Thickness(1),
                                        CornerRadius = new CornerRadius(5),
                                        Padding = new Thickness(8, 2),
                                        VerticalAlignment = VerticalAlignment.Center,
                                        Child = new TextBlock
                                        {
                                            Text = "Version 2.0",
                                            FontSize = 11,
                                            FontWeight = FontWeight.SemiBold,
                                            Foreground = new SolidColorBrush(Color.Parse("#8AD4C6")),
                                        },
                                    },
                                },
                            },
                        },
                    },
                },
            },
        };

        var body = new StackPanel
        {
            Margin = new Thickness(26, 20, 26, 22),
            Spacing = 14,
            Children =
            {
                new TextBlock
                {
                    Text = "Design living microscopic creatures, sculpt shifting aquatic biomes, splice hybrid lineages, and watch evolution unfold in real time — from beginner-friendly Snap-In Genes all the way to full classic Darwinbots RPN DNA.",
                    TextWrapping = TextWrapping.Wrap,
                    FontSize = 13,
                    LineHeight = 20,
                    Foreground = new SolidColorBrush(Color.Parse("#E6EFF3")),
                },
                SectionCard(
                    "HERITAGE & CREDITS",
                    "Inspired by and compatible with classic Darwinbots 2 — created by Carlo Comis, expanded by Eric Li (Numsgil), Botsareus, and decades of the Darwinbots artificial life community.\n\nModern Bio-Lab Edition: Rust simulation core, Avalonia wet-lab microscopy interface, Snap-In Gene Workshop, cellular powers, campaign fieldwork, and procedural chamber soundtrack."),
                SectionCard(
                    "TECHNOLOGY & LICENSE",
                    "Simulation Core: Rust 1.96 (CPU + experimental wgpu compute) · Desktop UI: .NET 10 / Avalonia 12 · Audio: Procedural stereo chamber synth & wet-lab SFX · Preserves classic .sim, .db3s, and RPN DNA compatibility.\n\nOpen-source artificial life software."),
                close,
            },
        };

        Content = new StackPanel { Children = { hero, body } };
    }

    private static Border SectionCard(string title, string text) => new()
    {
        Background = new SolidColorBrush(Color.Parse("#343D44")),
        BorderBrush = new SolidColorBrush(Color.Parse("#4D5C67")),
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(8),
        Padding = new Thickness(14, 11),
        Child = new StackPanel
        {
            Spacing = 5,
            Children =
            {
                new TextBlock
                {
                    Text = title,
                    FontFamily = DesktopFonts.Heading,
                    FontSize = 10.5,
                    FontWeight = FontWeight.SemiBold,
                    LetterSpacing = 1.3,
                    Foreground = new SolidColorBrush(Color.Parse("#7ED0C1")),
                },
                new TextBlock
                {
                    Text = text,
                    TextWrapping = TextWrapping.Wrap,
                    FontSize = 12,
                    LineHeight = 18,
                    Foreground = new SolidColorBrush(Color.Parse("#C4D2DA")),
                },
            },
        },
    };
}
