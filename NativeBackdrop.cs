using System;
using System.Runtime.InteropServices;

// DWM owns the actual Mica material. Never call these attributes on Windows 10.
// The installer manifest and .NET 8 both report the real Windows build number.
static class NativeBackdrop
{
    const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    const int DWMWA_SYSTEMBACKDROP_TYPE = 38;
    const int DWMSBT_NONE = 1;
    const int DWMSBT_MAINWINDOW = 2;
    const int DWMWCP_DONOTROUND = 1;

    public static bool SupportsMica =>
        Environment.OSVersion.Platform == PlatformID.Win32NT &&
        Environment.OSVersion.Version.Major >= 10 &&
        Environment.OSVersion.Version.Build >= 22621;

    [StructLayout(LayoutKind.Sequential)]
    struct Margins { public int Left, Right, Top, Bottom; }

    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    [DllImport("dwmapi.dll")]
    static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out int value, int size);

    [DllImport("dwmapi.dll")]
    static extern int DwmExtendFrameIntoClientArea(IntPtr hwnd, ref Margins margins);

    static int Set(IntPtr hwnd, int attribute, int value) =>
        DwmSetWindowAttribute(hwnd, attribute, ref value, sizeof(int));

    public static bool TryMica(IntPtr hwnd)
    {
        if (!Hardware.Accelerated || !SupportsMica || hwnd == IntPtr.Zero) return false;
        try
        {
            // Match the existing dark, square-corner UI and extend the frame
            // through the client area, including our custom title bar.
            Set(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, 1);
            var full = new Margins { Left = -1, Right = -1, Top = -1, Bottom = -1 };
            if (DwmExtendFrameIntoClientArea(hwnd, ref full) >= 0 &&
                Set(hwnd, DWMWA_SYSTEMBACKDROP_TYPE, DWMSBT_MAINWINDOW) >= 0)
            {
                Set(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, DWMWCP_DONOTROUND);
                return true;
            }
        }
        catch (DllNotFoundException) { }
        catch (EntryPointNotFoundException) { }

        // A failure must leave a normal window so the original Acrylic path
        // can be used as a safe fallback.
        Disable(hwnd);
        return false;
    }

    public static void Disable(IntPtr hwnd)
    {
        if (!SupportsMica || hwnd == IntPtr.Zero) return;
        try
        {
            Set(hwnd, DWMWA_SYSTEMBACKDROP_TYPE, DWMSBT_NONE);
            var empty = new Margins();
            DwmExtendFrameIntoClientArea(hwnd, ref empty);
        }
        catch (DllNotFoundException) { }
        catch (EntryPointNotFoundException) { }
    }

    // Used by the CI smoke test to verify the actual DWM attribute rather
    // than just checking that the window constructor completed.
    public static bool IsMicaConfigured(IntPtr hwnd) =>
        SupportsMica &&
        DwmGetWindowAttribute(hwnd, DWMWA_SYSTEMBACKDROP_TYPE, out int mode, sizeof(int)) >= 0 &&
        mode == DWMSBT_MAINWINDOW;
}
