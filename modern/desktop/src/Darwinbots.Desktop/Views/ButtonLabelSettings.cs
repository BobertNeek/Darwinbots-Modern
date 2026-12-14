using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Darwinbots.Desktop.Controls;
using Darwinbots.Desktop.Core;
using Darwinbots.Desktop.Services;

namespace Darwinbots.Desktop.Views;

/// <summary>Desktop-only display preference. No fields enter legacy settings
/// presets, loaded worlds, or the experimental app.</summary>
internal static class ButtonLabelSettings
{
    private const string Caption = "Always show button labels";
    private static readonly ConditionalWeakTable<IDesktopStorageService, Preference> Preferences = new();

    private static Preference For(IDesktopStorageService store) =>
        Preferences.GetValue(store, static storage => new Preference(storage as AvaloniaDesktopStorageService));

    public static void Bind(Window owner, IDesktopStorageService storage, Func<bool>? enableShortcut = null)
    {
        var preference = For(storage);
        void Apply() => ActionIcon.SetAlwaysShowLabels(owner, preference.Enabled);
        Apply();
        preference.Changed += Apply;
        // The visible menu remains available. Also offer a real, window-local
        // shortcut from the playfield or Setup, without relying on menu focus.
        owner.AddHandler(InputElement.KeyDownEvent, async (_, args) =>
        {
            if (args.Handled || args.Key != Key.S || args.KeyModifiers != KeyModifiers.Alt || enableShortcut?.Invoke() == false
                || owner.OwnedWindows.Any(window => window.IsVisible))
                return;
            args.Handled = true;
            await OpenAsync(owner, storage);
        }, RoutingStrategies.Tunnel);
        owner.Closed += (_, _) => preference.Changed -= Apply;
    }

    public static MenuItem CreateMenuItem(Func<Task> open)
    {
        var item = new MenuItem { Name = "InterfaceSettingsMenuItem", Header = "Interface settings…" };
        AutomationProperties.SetName(item, "Interface settings");
        item.Click += async (_, _) => await open();
        return item;
    }

    public static async Task OpenAsync(Window owner, IDesktopStorageService storage)
    {
        var preference = For(storage);
        var description = new TextBlock
        {
            Text = "Hover over a button or use Tab to see what it does. Turn this on to keep labels next to the icons.",
            TextWrapping = TextWrapping.Wrap,
        };
        var labels = new CheckBox { Name = "AlwaysShowButtonLabels", Content = Caption, IsChecked = preference.Enabled };
        AutomationProperties.SetName(labels, Caption);
        var error = new TextBlock { TextWrapping = TextWrapping.Wrap, IsVisible = false };
        AutomationProperties.SetLiveSetting(error, AutomationLiveSetting.Polite);
        // Deliberately worded choices: this dialog explains the preference rather
        // than introducing two unexplained symbols while it's turned off.
        var save = new Button { Name = "SaveButtonLabelsPreference", Content = "Save preference", IsDefault = true };
        var cancel = new Button { Content = "Cancel", IsCancel = true };
        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 8, Children = { cancel, save },
        };
        var window = new Window
        {
            Title = "Interface settings",
            Width = 420, MaxWidth = 420, MinWidth = 320,
            SizeToContent = SizeToContent.Height, CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new StackPanel
            {
                Margin = new Thickness(16), Spacing = 12,
                Children = { description, labels, error, actions },
            },
        };
        var saving = false;
        window.Opened += (_, _) => labels.Focus(NavigationMethod.Tab);
        window.Closing += (_, args) => args.Cancel = saving;
        cancel.Click += (_, _) => window.Close();
        save.Click += async (_, _) =>
        {
            if (saving) return;
            saving = true;
            labels.IsEnabled = save.IsEnabled = cancel.IsEnabled = false;
            error.IsVisible = false;
            try
            {
                await preference.SaveAsync(labels.IsChecked == true);
                saving = false;
                window.Close();
            }
            catch (Exception problem) when (problem is IOException or UnauthorizedAccessException)
            {
                error.Text = "Couldn’t save the label preference. Your current setting is unchanged.";
                error.IsVisible = true;
            }
            finally
            {
                saving = false;
                labels.IsEnabled = save.IsEnabled = cancel.IsEnabled = true;
            }
        };
        await window.ShowDialog(owner);
    }

    private sealed class Preference(AvaloniaDesktopStorageService? files)
    {
        public bool Enabled { get; private set; } = files?.LoadAlwaysShowButtonLabels() ?? false;
        public event Action? Changed;

        public async Task SaveAsync(bool value)
        {
            if (Enabled == value) return;
            if (files is not null) await files.SaveAlwaysShowButtonLabelsAsync(value);
            Enabled = value;
            Changed?.Invoke();
        }
    }
}
