using System.Runtime.InteropServices;
using Avalonia.Controls;

namespace Darwinbots.Desktop.Services;

/// <summary>
/// Applies dark wet-lab DWM window titlebar styling on Windows 10 &amp; 11 so no window
/// displays the default bright white Windows 10 title bar.
/// </summary>
public static class WindowChromeHelper
{
    private const int DwmwaUseImmersiveDarkModeBefore20H1 = 19;
    private const int DwmwaUseImmersiveDarkMode = 20;
    private const int DwmwaBorderColor = 34;
    private const int DwmwaCaptionColor = 35;
    private const int DwmwaTextColor = 36;

    // Wet-lab slate #283138 as Win32 COLORREF (0x00BBGGRR)
    private const int WetLabCaptionColorRef = 0x00383128;
    private const int WetLabBorderColorRef = 0x00584B41;
    private const int WetLabTextColorRef = 0x00F2ECE8;

    public static void ApplyDarkTitleBar(Window window)
    {
        if (!OperatingSystem.IsWindows()) return;
        try
        {
            var handle = window.TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
            if (handle == IntPtr.Zero) return;

            var dark = 1;
            _ = DwmSetWindowAttribute(handle, DwmwaUseImmersiveDarkMode, ref dark, sizeof(int));
            _ = DwmSetWindowAttribute(handle, DwmwaUseImmersiveDarkModeBefore20H1, ref dark, sizeof(int));

            var caption = WetLabCaptionColorRef;
            _ = DwmSetWindowAttribute(handle, DwmwaCaptionColor, ref caption, sizeof(int));

            var border = WetLabBorderColorRef;
            _ = DwmSetWindowAttribute(handle, DwmwaBorderColor, ref border, sizeof(int));

            var text = WetLabTextColorRef;
            _ = DwmSetWindowAttribute(handle, DwmwaTextColor, ref text, sizeof(int));
        }
        catch
        {
            // Ignore on older/headless/non-DWM environments.
        }
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);
}
