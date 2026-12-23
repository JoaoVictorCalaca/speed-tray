using System;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace SpeedTray;

internal static class Native
{
    private const int DarkMode = 20;
    private const int CornerPreference = 33, RoundCorners = 2;
    private const int BackdropType = 38, AcrylicBackdrop = 3;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool SetForegroundWindow(IntPtr hwnd);

    /// <summary>Faz o Acrylic seguir o tema claro ou escuro dos aplicativos.</summary>
    public static void ApplySystemTheme(IntPtr hwnd)
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        int dark = key?.GetValue("AppsUseLightTheme") is 0 ? 1 : 0;
        DwmSetWindowAttribute(hwnd, DarkMode, ref dark, sizeof(int));
    }

    /// <summary>Cantos arredondados e fundo Acrylic. Devolve false se o Windows não tiver Acrylic (antes do 11 22H2).</summary>
    public static bool ApplyWindows11Look(IntPtr hwnd)
    {
        int corner = RoundCorners, backdrop = AcrylicBackdrop;
        DwmSetWindowAttribute(hwnd, CornerPreference, ref corner, sizeof(int));
        return DwmSetWindowAttribute(hwnd, BackdropType, ref backdrop, sizeof(int)) == 0;
    }
}
