using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Darwinbots.Desktop.Views;
using Xunit;

[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace Darwinbots.Desktop.Tests;

public sealed class ControlSurfaceBindingTests
{
    private static readonly Regex EventBinding = new(
        "\\b(?:Click|KeyDown|ValueChanged|SelectionChanged|IsCheckedChanged|Opened|Closed|PointerPressed|PointerMoved|PointerReleased|DoubleTapped)=\"(?<handler>[A-Za-z_][A-Za-z0-9_]*)\"",
        RegexOptions.CultureInvariant);

    [Fact]
    public void EveryDeclaredControlEventResolvesToARealHandler()
    {
        var surfaces = new[]
        {
            new Surface("PondHomeWindow.axaml", typeof(PondHomeWindow), 8),
            new Surface("SurvivalWindow.axaml", typeof(SurvivalWindow), 16),
            new Surface("MainWindow.axaml", typeof(MainWindow), 78),
            // Compact setup + General tab audio/graphics/controls routes.
            new Surface("SetupWindow.axaml", typeof(SetupWindow), 30),
            new Surface("AdvancedSettingsWindow.axaml", typeof(AdvancedSettingsWindow), 4),
            new Surface("GlobalSettingsWindow.axaml", typeof(GlobalSettingsWindow), 12),
            new Surface("DnaEditorWindow.axaml", typeof(DnaEditorWindow), 4),
            // Includes selecting the starting recipe, saving/loading a draft, and syncing raw RPN from Snap-In Genes.
            new Surface("BotWorkshopWindow.axaml", typeof(BotWorkshopWindow), 12),
            new Surface("CampaignLobbyWindow.axaml", typeof(CampaignLobbyWindow), 3),
        };

        foreach (var surface in surfaces)
        {
            var xaml = File.ReadAllText(Path.Combine(ViewsDirectory(), surface.File));
            var handlers = EventBinding.Matches(xaml)
                .Select(match => match.Groups["handler"].Value)
                .Distinct(StringComparer.Ordinal)
                .OrderBy(value => value, StringComparer.Ordinal)
                .ToArray();

            Assert.Equal(surface.ExpectedHandlers, handlers.Length);
            foreach (var handler in handlers)
            {
                var method = surface.CodeBehind.GetMethod(
                    handler,
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                Assert.True(method is not null, $"{surface.File} binds missing handler {handler}");
            }

            // Compact Setup tabs are a mutually-exclusive checked-state pair. All older command
            // buttons still need a Click route; accepting an arbitrary event for all would hide dead controls.
            var tabs = new HashSet<string>(StringComparer.Ordinal) { "CompactCulture", "CompactWorld" };
            foreach (Match control in Regex.Matches(xaml, "<(?<kind>Button|RadioButton)\\s(?<attributes>[^>]*)>"))
            {
                var attributes = control.Groups["attributes"].Value;
                var name = Regex.Match(attributes, "x:Name=\"(?<name>[^\"]+)\"").Groups["name"].Value;
                if (surface.CodeBehind == typeof(SetupWindow) && (name is "CompactCulture" or "CompactWorld"))
                {
                    Assert.True(tabs.Remove(name), $"Duplicate compact setup tab {name}");
                    Assert.Equal("RadioButton", control.Groups["kind"].Value);
                    Assert.Contains("GroupName=\"CompactSetup\"", attributes, StringComparison.Ordinal);
                    Assert.Contains("IsCheckedChanged=\"CompactSection_IsCheckedChanged\"", attributes, StringComparison.Ordinal);
                }
                else
                    Assert.Contains("Click=\"", attributes, StringComparison.Ordinal);
            }
            if (surface.CodeBehind == typeof(SetupWindow))
                Assert.Empty(tabs);
            foreach (Match item in Regex.Matches(xaml, "<MenuItem\\b(?<attributes>[^>]*)/>"))
                Assert.Contains("Click=\"", item.Groups["attributes"].Value, StringComparison.Ordinal);
        }
    }

    private static string ViewsDirectory([CallerFilePath] string source = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(source)!, "..", "..", "src", "Darwinbots.Desktop", "Views"));

    private sealed record Surface(string File, Type CodeBehind, int ExpectedHandlers);
}
