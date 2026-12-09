using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Darwinbots.Desktop.Services;

namespace Darwinbots.Desktop.Views;

public sealed partial class BotWorkshopWindow
{
    private WorkshopDraftLibrary? _draftLibrary;
    private bool _draftOperation;

    internal void UseDraftLibrary(IDesktopStorageService storage)
    {
        if (storage is not AvaloniaDesktopStorageService files) return;
        _draftLibrary = new WorkshopDraftLibrary(files.WorkshopDraftDirectory());
        DraftActions.IsVisible = true;
    }

    private async void SaveWorkshopDraftClicked(object? sender, RoutedEventArgs e)
    {
        if (_draftLibrary is not { } library || !BeginDraftOperation()) return;
        try
        {
            if (UseCustomRawRpnToggle.IsChecked == true && string.IsNullOrWhiteSpace(RawRpnEditor.Text))
            {
                ShowDraftStatus("Custom Raw RPN is enabled, but the editor is empty. Enter DNA or uncheck Custom Raw RPN.");
                return;
            }
            var recipe = ReadRecipe(FounderName.Text?.Trim() ?? "");
            var added = await library.SaveNewAsync(recipe);
            ShowDraftStatus(added
                ? $"Saved {recipe.Name} as a draft. No founder was added."
                : "A saved draft already has this name. Choose a different name to keep another version.");
        }
        catch (ArgumentException) { ShowDraftStatus("Give this draft a valid name first."); }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            ShowDraftStatus("Couldn’t save this draft. Your fields and earlier drafts are unchanged.");
        }
        finally { EndDraftOperation(); }
    }

    private async void LoadWorkshopDraftClicked(object? sender, RoutedEventArgs e)
    {
        if (_draftLibrary is not { } library || !BeginDraftOperation()) return;
        try
        {
            var drafts = await library.ListAsync();
            if (drafts.Recipes.Count == 0)
            {
                ShowDraftStatus(drafts.Unreadable == 0
                    ? "No saved Workshop drafts yet."
                    : "No saved drafts could be read. Your draft was not changed.");
                return;
            }

            if (await ChooseSavedDraftAsync(drafts) is { } recipe)
            {
                ApplyRecipe(recipe, recipe.Name);
                ShowDraftStatus($"Loaded {recipe.Name} into this draft. No founder was added.");
            }
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            ShowDraftStatus("Couldn’t read the saved drafts. Your draft was not changed.");
        }
        finally { EndDraftOperation(); }
    }

    private bool BeginDraftOperation()
    {
        if (_draftOperation || !ReleaseButton.IsEnabled) return false;
        _draftOperation = true;
        ReleaseButton.IsEnabled = CancelButton.IsEnabled = false;
        SaveWorkshopDraftButton.IsEnabled = LoadWorkshopDraftButton.IsEnabled = false;
        WorkshopDraftStatus.IsVisible = false;
        return true;
    }

    private void EndDraftOperation()
    {
        _draftOperation = false;
        ReleaseButton.IsEnabled = CancelButton.IsEnabled = true;
        SaveWorkshopDraftButton.IsEnabled = LoadWorkshopDraftButton.IsEnabled = true;
    }

    private void ShowDraftStatus(string message)
    {
        WorkshopDraftStatus.Text = message;
        WorkshopDraftStatus.IsVisible = true;
    }

    private Task<WorkshopFounderRecipe?> ChooseSavedDraftAsync(WorkshopDraftList drafts)
    {
        var list = new ListBox
        {
            Name = "SavedWorkshopDraftList",
            ItemsSource = drafts.Recipes.Select(recipe => recipe.Name).ToArray(),
            SelectedIndex = 0,
        };
        AutomationProperties.SetName(list, "Saved Workshop drafts");
        var load = new Button { Name = "ConfirmWorkshopDraftLoad", Content = "Load into draft", IsDefault = true };
        var cancel = new Button { Name = "CancelWorkshopDraftLoad", Content = "Cancel", IsCancel = true };
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8,
            Margin = new Thickness(0, 10, 0, 0), Children = { cancel, load },
        };
        var description = new TextBlock
        {
            Text = "Loading replaces the fields in this draft. It doesn’t add or change any cells.",
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8),
        };
        if (drafts.Unreadable > 0)
            description.Text += " Some saved drafts could not be read; those files were left alone.";
        DockPanel.SetDock(description, Dock.Top);
        DockPanel.SetDock(buttons, Dock.Bottom);
        var picker = new Window
        {
            Title = "Load Workshop draft", Width = 360, Height = 290, MinWidth = 320, MinHeight = 250,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new DockPanel { Margin = new Thickness(14), Children = { description, buttons, list } },
        };
        picker.Opened += (_, _) => Dispatcher.UIThread.Post(() =>
        {
            if (picker.IsVisible && list.ContainerFromIndex(list.SelectedIndex) is ListBoxItem selected)
                selected.Focus(NavigationMethod.Tab);
        }, DispatcherPriority.Loaded);
        cancel.Click += (_, _) => picker.Close();
        load.Click += (_, _) =>
        {
            var index = list.SelectedIndex;
            if (index >= 0 && index < drafts.Recipes.Count) picker.Close(drafts.Recipes[index]);
        };
        list.SelectionChanged += (_, _) => load.IsEnabled = list.SelectedIndex >= 0;
        return picker.ShowDialog<WorkshopFounderRecipe?>(this);
    }
}
