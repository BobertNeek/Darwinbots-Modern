using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Darwinbots.Desktop.Services;

namespace Darwinbots.Desktop.Views;

public sealed partial class CampaignLobbyWindow : Window
{
    private static readonly Lazy<Bitmap> CampaignArt = new(() =>
    {
        using var stream = AssetLoader.Open(new Uri("avares://Darwinbots.Desktop/Assets/Microscopy/missions.png"));
        return new Bitmap(stream);
    });
    private bool _fromHome;

    internal CampaignLobbyWindow(IReadOnlyList<CampaignMission> missions, Size ownerSize)
    {
        InitializeComponent();
        RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Dark;
        Width = ownerSize.Width > 24 ? Math.Min(880, ownerSize.Width - 24) : 696;
        Height = ownerSize.Height > 24 ? Math.Min(574, ownerSize.Height - 24) : 480;
        Banner.Height = Math.Min(136, Math.Max(84, (Width - 290) * .235));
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
            var title = new TextBlock { Text = mission.Title, TextWrapping = TextWrapping.Wrap, FontWeight = FontWeight.SemiBold };
            var state = new TextBlock
            {
                Text = mission.UnavailableReason ?? (mission.IsTutorial ? "Tutorial" : "Field mission"),
                TextWrapping = TextWrapping.Wrap,
                Foreground = Brush.Parse("#A4C7BC"),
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

    internal void ShowProgress(MissionJournal journal, bool fromHome = false)
    {
        _fromHome = fromHome;
        if (fromHome) BackToPond.Content = "Back";
        var count = 0;
        var next = -1;
        for (var i = 0; i < MissionList.ItemCount; i++)
        {
            if (MissionList.Items[i] is not ListBoxItem { Tag: CampaignMission mission, Content: StackPanel content } item)
                continue;
            if (!journal.HasCleared(mission))
            {
                if (next < 0 && mission.CanStart) next = i;
                continue;
            }
            count++;
            var state = (TextBlock)content.Children[1];
            state.Text = mission.IsTutorial ? "Tutorial  ·  Cleared" : "Field mission  ·  Cleared";
            state.Foreground = Brush.Parse("#9DF1BA");
            AutomationProperties.SetName(item, $"{mission.Title}, {state.Text}");
        }
        ProgressText.Text = $"{count} / {MissionList.ItemCount} cleared";
        if (next >= 0) MissionList.SelectedIndex = next;
        MissionList_SelectionChangedCore();
        if (journal.Error is { } error) MissionStatus.Text = error;
    }

    private CampaignMission? SelectedMission => (MissionList.SelectedItem as ListBoxItem)?.Tag as CampaignMission;

    private void MissionList_SelectionChanged(object? sender, SelectionChangedEventArgs e) => MissionList_SelectionChangedCore();

    private void MissionList_SelectionChangedCore()
    {
        if (SelectedMission is not { } mission) return;
        BriefScroll.Offset = default;
        var strip = mission.Id switch
        {
            "nursery" => 0, "cannibal" => 1, "leviathan" => 2,
            "pandemic" => 3, "symbiosis" => 4, _ => 5,
        };
        var art = CampaignArt.Value;
        var height = art.PixelSize.Height / 6;
        MissionArt.Source = new CroppedBitmap
        {
            Source = art, SourceRect = new PixelRect(0, strip * height + 3, art.PixelSize.Width, height - 6),
        };
        MissionTitle.Text = mission.Title;
        MissionBrief.Text = mission.Brief;
        MissionObjective.Text = mission.Objective;
        RestrictionsHeading.IsVisible = RestrictionsText.IsVisible = mission.Restrictions is not null;
        RestrictionsText.Text = mission.Restrictions;
        MissionStatus.Text = mission.UnavailableReason ?? (_fromHome
            ? "Choose your founder’s traits before the first cycle."
            : "Your pond waits here while you play. Return from the mission menu.");
        StartMission.IsEnabled = mission.CanStart;
    }

    private void BackToPond_Click(object? sender, RoutedEventArgs e) => Close(null);

    private void StartMission_Click(object? sender, RoutedEventArgs e)
    {
        if (SelectedMission is { CanStart: true } mission) Close(mission);
    }
}
