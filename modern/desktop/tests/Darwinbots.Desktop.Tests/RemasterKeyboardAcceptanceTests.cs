using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Darwinbots.Desktop.Core;
using Darwinbots.Desktop.Views;
using Xunit;

namespace Darwinbots.Desktop.Tests;

public sealed class RemasterKeyboardAcceptanceTests
{
    [Theory]
    [InlineData("StarterMode", StartingMode.StarterBotsAndVegetables)]
    [InlineData("ZerobotMode", StartingMode.Zerobots)]
    [InlineData("ZerobotVegetableMode", StartingMode.ZerobotsAndVegetables)]
    public async Task KeyboardLaunchHonorsEachPreset(string name, StartingMode expected)
    {
        await DesktopTestApplication.Session.Dispatch(() =>
        {
            var window = new SetupWindow(new AuditStorageService())
                { WindowState = WindowState.Normal, Width = 1024, Height = 768 };
            WorldSetupOptions? launched = null;
            window.WorldCreated += request => launched = request;
            try
            {
                window.Show();
                if (window.FindControl<Border>("OnboardingPanel")!.IsVisible)
                    window.FindControl<Button>("OnboardingGotItButton")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                window.UpdateLayout();
                var preset = window.FindControl<RadioButton>(name)!;
                Assert.True(preset.Focus());
                PressSpace();
                Assert.True(preset.IsChecked);
                Assert.True(window.FindControl<Button>("CreateWorldButton")!.Focus());
                PressSpace();
                Assert.NotNull(launched);
                Assert.Equal(expected, launched.StartingMode);
            }
            finally { if (window.IsVisible) window.Close(); }

            void PressSpace()
            {
                window.KeyPress(Key.Space, RawInputModifiers.None, PhysicalKey.Space, null);
                if (window.IsVisible) window.KeyRelease(Key.Space, RawInputModifiers.None, PhysicalKey.Space, null);
            }
        }, CancellationToken.None);
    }
}
