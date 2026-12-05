using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Darwinbots.Desktop.Services;

namespace Darwinbots.Desktop.Views;

public sealed partial class CampaignLobbyWindow : Window
{
    internal CampaignLobbyWindow(IReadOnlyList<CampaignMission> missions, Size ownerSize)
    {
        InitializeComponent();
        RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Dark;
        Width = ownerSize.Width > 24 ? Math.Min(840, ownerSize.Width - 24) : 696;
        Height = ownerSize.Height > 24 ? Math.Min(480, ownerSize.Height - 24) : 480;
        if (Width < 600)
        {
            MissionBody.ColumnDefinitions = new("*");
            MissionBody.RowDefinitions = new("144,*");
            Grid.SetColumn(BriefPane, 0);
            Grid.SetRow(BriefPane, 1);
            BriefPane.BorderThickness = new(0, 1, 0, 0);
        }
        else if (Width < 760)
        {
            MissionBody.ColumnDefinitions[0].Width = new GridLength(188);
        }

        foreach (var mission in missions)
        {
            var title = new TextBlock { Text = mission.Title, TextWrapping = TextWrapping.Wrap };
            var state = new TextBlock
            {
                Text = mission.UnavailableReason ?? (mission.IsTutorial ? "Tutorial" : "Field level"),
                TextWrapping = TextWrapping.Wrap,
                Foreground = Brush.Parse("#B0B9B2"),
                FontSize = 13,
            };
            var item = new ListBoxItem
            {
                Tag = mission,
                Content = new StackPanel { Spacing = 3, Children = { title, state } },
            };
            AutomationProperties.SetName(item, $"{title.Text}, {state.Text}");
            MissionList.Items.Add(item);
        }
        MissionList.SelectedIndex = 0;
        Opened += (_, _) =>
        {
            if (MissionList.SelectedItem is ListBoxItem item) item.Focus();
        };
    }

    private CampaignMission? SelectedMission => (MissionList.SelectedItem as ListBoxItem)?.Tag as CampaignMission;

    private void MissionList_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (SelectedMission is not { } mission) return;
        MissionTitle.Text = mission.Title;
        MissionBrief.Text = mission.Brief;
        MissionObjective.Text = mission.Objective;
        RestrictionsHeading.IsVisible = RestrictionsText.IsVisible = mission.Restrictions is not null;
        RestrictionsText.Text = mission.Restrictions;
        MissionStatus.Text = mission.UnavailableReason ?? "Starting opens a new pond. Save this pond first if you want to return to it.";
        StartMission.IsEnabled = mission.CanStart;
    }

    private void BackToPond_Click(object? sender, RoutedEventArgs e) => Close(null);

    private void StartMission_Click(object? sender, RoutedEventArgs e)
    {
        if (SelectedMission is { CanStart: true } mission) Close(mission);
    }
}
