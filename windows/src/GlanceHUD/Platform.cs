using System;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using GlanceCore;
using static GlanceHUD.NativeMethods;

namespace GlanceHUD;

/// <summary>
/// The primary monitor, in physical pixels (the process is per-monitor-v2 DPI aware). Its top-left corner is
/// always (0, 0) in virtual-screen coordinates; <see cref="Scale"/> is its DPI / 96.
/// </summary>
internal readonly record struct PrimaryScreen(RECT Bounds, RECT WorkArea, double Scale)
{
    public static PrimaryScreen Get()
    {
        var monitor = MonitorFromPoint(new POINT { X = 0, Y = 0 }, MONITOR_DEFAULTTOPRIMARY);
        var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        if (monitor == IntPtr.Zero || !GetMonitorInfo(monitor, ref info))
        {
            // Not expected; WinForms' Screen class reaches the same data another way.
            var screen = System.Windows.Forms.Screen.PrimaryScreen
                ?? throw new InvalidOperationException("No primary monitor.");
            info.rcMonitor = ToRect(screen.Bounds);
            info.rcWork = ToRect(screen.WorkingArea);
        }
        var scale = 1.0;
        if (monitor != IntPtr.Zero && GetDpiForMonitor(monitor, MDT_EFFECTIVE_DPI, out var dpiX, out _) == 0 && dpiX > 0)
            scale = dpiX / 96.0;
        return new PrimaryScreen(info.rcMonitor, info.rcWork, scale);
    }

    /// <summary>The work area (screen minus taskbar) in device-independent pixels.</summary>
    public RectD WorkAreaDip => new(WorkArea.Left / Scale, WorkArea.Top / Scale, WorkArea.Width / Scale, WorkArea.Height / Scale);

    private static RECT ToRect(System.Drawing.Rectangle r) =>
        new() { Left = r.Left, Top = r.Top, Right = r.Right, Bottom = r.Bottom };
}

internal static class KeyboardLayout
{
    /// <summary>
    /// The virtual key the physical key at <paramref name="scanCode"/> produces under the keyboard layout of the
    /// foreground window (falling back to this thread's layout). 0 if the layout has no key there.
    /// </summary>
    public static uint VirtualKeyForScanCode(uint scanCode)
    {
        var foreground = GetForegroundWindow();
        var thread = foreground != IntPtr.Zero ? GetWindowThreadProcessId(foreground, IntPtr.Zero) : 0;
        var layout = GetKeyboardLayout(thread);
        if (layout == IntPtr.Zero) layout = GetKeyboardLayout(0);
        return MapVirtualKeyEx(scanCode, MAPVK_VSC_TO_VK_EX, layout);
    }
}

/// <summary>Windows Credential Manager, the counterpart of the macOS Keychain lookup.</summary>
internal static class CredentialStore
{
    /// <summary>
    /// The secret of the generic credential <paramref name="target"/> ("GlanceHUD" for Claude, "GlanceHUD-OpenAI",
    /// "GlanceHUD-Gemini"), as stored by e.g. <c>cmdkey /generic:GlanceHUD /user:anthropic-api-key /pass</c>;
    /// null if there is none.
    /// </summary>
    public static string? ReadApiKey(string target)
    {
        if (!CredRead(target, CRED_TYPE_GENERIC, 0, out var pointer))
        {
            var error = Marshal.GetLastPInvokeError();
            if (error != ERROR_NOT_FOUND) Log.Error($"CredRead failed with error {error}");
            return null;
        }
        try
        {
            var credential = Marshal.PtrToStructure<CREDENTIAL>(pointer);
            if (credential.CredentialBlobSize == 0 || credential.CredentialBlob == IntPtr.Zero) return null;
            var blob = new byte[credential.CredentialBlobSize];
            Marshal.Copy(credential.CredentialBlob, blob, 0, blob.Length);
            return ApiKeySource.DecodeCredentialBlob(blob);
        }
        finally
        {
            CredFree(pointer);
        }
    }
}

internal static class AppIcon
{
    /// <summary>The #2578B0 viewfinder icon (the same .ico the exe carries), at the size closest to <paramref name="size"/>.</summary>
    public static System.Drawing.Icon Load(System.Drawing.Size size)
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("GlanceHUD.ico")
            ?? throw new InvalidOperationException("Icon resource missing.");
        return new System.Drawing.Icon(stream, size);
    }
}

/// <summary>
/// The app has no console, so errors go to %LOCALAPPDATA%\GlanceHUD\glancehud.log (kept under ~1 MB by rotating
/// to glancehud.old.log). Never throws.
/// </summary>
internal static class Log
{
    private static readonly object Gate = new();

    public static string DirectoryPath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GlanceHUD");

    public static string FilePath { get; } = Path.Combine(DirectoryPath, "glancehud.log");

    public static void Info(string message) => Write("INFO", message, null);

    public static void Error(string message, Exception? exception = null) => Write("ERROR", message, exception);

    private static void Write(string level, string message, Exception? exception)
    {
        try
        {
            var line = string.Create(CultureInfo.InvariantCulture,
                $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [{level}] {message}");
            if (exception is not null) line += Environment.NewLine + exception;
            lock (Gate)
            {
                Directory.CreateDirectory(DirectoryPath);
                var file = new FileInfo(FilePath);
                if (file.Exists && file.Length > 1_000_000)
                    File.Move(FilePath, Path.Combine(DirectoryPath, "glancehud.old.log"), overwrite: true);
                File.AppendAllText(FilePath, line + Environment.NewLine);
            }
        }
        catch (Exception)
        {
            // Logging must never take the app down.
        }
    }
}
