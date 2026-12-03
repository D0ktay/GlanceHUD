using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Text;
using System.Windows.Interop;
using System.Windows.Threading;
using GlanceCore;
using static GlanceHUD.NativeMethods;

namespace GlanceHUD;

/// <summary>
/// <c>GlanceHUD --selftest report.txt</c>: exercises the Windows-only parts against the real desktop (window
/// styles, capture exclusion, focus, hotkeys, screen capture, credential lookup, tray icon) and writes what it
/// found. Sends no request to the API and leaves the config file alone. The HUD flashes on screen for about
/// three seconds. Exit code 0 when every hard check passed.
/// </summary>
internal static class SelfTest
{
    private const string LongBody =
        "ÖZ-TEST 0123456789 ğüşıöç ĞÜŞİÖÇ — bu satırlar kutunun içini doldurmak için yazıldı.\n";

    public static int Run(string reportPath)
    {
        var report = new StringBuilder();
        var failures = new List<string>();
        void Line(string text) => report.AppendLine(text);
        void Check(string name, bool passed, string detail)
        {
            Line($"[{(passed ? "PASS" : "FAIL")}] {name}: {detail}");
            if (!passed) failures.Add(name);
        }
        void Note(string name, string detail) => Line($"[INFO] {name}: {detail}");

        try
        {
            Note("os", Environment.OSVersion.VersionString);
            var screen = PrimaryScreen.Get();
            Note("primary screen", $"{screen.Bounds.Width}x{screen.Bounds.Height} px, work area " +
                $"{screen.WorkArea.Width}x{screen.WorkArea.Height} px, scale {screen.Scale:0.##}");

            // --- HUD window: styles, capture exclusion, focus ---
            var config = AppConfig.Default with { ShowBox = true };
            var hud = new HudWindow(() => config);
            var hwnd = new WindowInteropHelper(hud).Handle;
            var body = new StringBuilder();
            for (var i = 0; i < 12; i++) body.Append(LongBody);
            hud.Render(new HudContent(HudPhase.Done, body.ToString(), "öz-test"));

            var exStyle = GetWindowLong(hwnd, GWL_EXSTYLE);
            const long wanted = WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW;
            Check("window styles", (exStyle & wanted) == wanted, $"exstyle 0x{exStyle:X8}");

            var affinityRead = GetWindowDisplayAffinity(hwnd, out var affinity);
            Check("display affinity", affinityRead && affinity == WDA_EXCLUDEFROMCAPTURE,
                affinityRead ? $"0x{affinity:X} (0x11 = excluded from capture)" : "could not be read");

            var foregroundBefore = GetForegroundWindow();
            GetWindowRect(hwnd, out var hidden);
            using var baseline = Grab(hidden);

            hud.SetVisible(true);
            Pump(900);
            GetWindowRect(hwnd, out var rect);
            Note("hud frame", $"{rect.Left},{rect.Top} {rect.Width}x{rect.Height} px");
            var bottomRight = Math.Abs(screen.WorkArea.Right - rect.Right - 20 * screen.Scale) <= 2
                && Math.Abs(screen.WorkArea.Bottom - rect.Bottom - 20 * screen.Scale) <= 2;
            Check("hud position", bottomRight, "bottom-right of the work area with the 20-unit margin");
            Check("focus", GetForegroundWindow() != hwnd,
                GetForegroundWindow() == foregroundBefore ? "foreground window unchanged" : "foreground changed, but not to the HUD");

            using var whileExcluded = Grab(rect);
            var excludedDiff = Difference(baseline, whileExcluded);

            // Control: with the exclusion off the same grab must show the box, or the check above proves nothing.
            SetWindowDisplayAffinity(hwnd, 0);
            Pump(900);
            using var whileVisible = Grab(rect);
            var visibleDiff = Difference(baseline, whileVisible);
            SetWindowDisplayAffinity(hwnd, WDA_EXCLUDEFROMCAPTURE);
            Pump(300);
            SaveNextTo(reportPath, "selftest-hud-visible.png", whileVisible);
            SaveNextTo(reportPath, "selftest-hud-excluded.png", whileExcluded);

            Note("capture difference", $"excluded {excludedDiff:P1}, not excluded {visibleDiff:P1}");
            if (visibleDiff < 0.2)
                Note("capture exclusion", "inconclusive: the HUD did not show up in a capture even without exclusion");
            else
                Check("capture exclusion", excludedDiff < 0.02, "the HUD is absent from a screen grab while it is on screen");
            hud.SetVisible(false);
            Pump(200);

            // --- Hotkeys: registration, and delivery of a simulated Ctrl+I ---
            using (var hotKeys = new HotKeyCenter())
            {
                var fired = new HashSet<string>();
                var specs = new List<HotKeySpec>();
                foreach (var spec in HotKeySpec.All)
                {
                    if (!ReferenceEquals(spec, HotKeySpec.TriggerAlternate)) { specs.Add(spec); continue; }
                    var vk = KeyboardLayout.VirtualKeyForScanCode(spec.ScanCode);
                    Note("alternate trigger key", $"scancode 0x{spec.ScanCode:X2} -> vk 0x{vk:X2}");
                    if (HotKeyPlan.Alternate(vk) is { } alternate) specs.Add(alternate);
                }
                foreach (var spec in specs)
                {
                    var status = hotKeys.Register(spec, () => fired.Add(spec.Name));
                    Check($"hotkey {spec.Label}", status == 0, status == 0 ? "registered" : $"error {status}");
                }

                Press(HotKeySpec.Trigger);
                Pump(500);
                Press(HotKeySpec.Toggle);
                Pump(500);
                // Injected keys may be unavailable on a locked or non-interactive session, so this is informational.
                Note("hotkey delivery", $"simulated Ctrl+I {(fired.Contains("trigger") ? "fired" : "did NOT fire")}, " +
                    $"Ctrl+, {(fired.Contains("toggle") ? "fired" : "did NOT fire")}");
            }

            // --- Screen capture through the real capturer ---
            var capture = new ScreenCapturer().CaptureJpegAsync(1024, 0.85, null);
            while (!capture.IsCompleted) Pump(50);
            if (capture.IsCompletedSuccessfully)
            {
                var jpeg = capture.Result;
                using var decoded = new Bitmap(new MemoryStream(jpeg));
                var expected = ImageSizing.Fit(screen.Bounds.Width, screen.Bounds.Height, 1024);
                Check("screen capture", decoded.Width == expected.Width && decoded.Height == expected.Height,
                    $"{jpeg.Length} bytes, {decoded.Width}x{decoded.Height} px");
                File.WriteAllBytes(Sibling(reportPath, "selftest-capture.jpg"), jpeg);
            }
            else
            {
                Check("screen capture", false, capture.Exception?.GetBaseException().Message ?? "cancelled");
            }

            // --- Credential Manager ---
            // The Claude credential ("GlanceHUD") is the one CI stores and compares; the others are reported.
            var key = CredentialStore.ReadApiKey(Provider.Claude.CredentialTarget());
            var expectedKey = Environment.GetEnvironmentVariable("GLANCE_SELFTEST_EXPECT_KEY");
            if (string.IsNullOrEmpty(expectedKey))
                Note("credential", key is null ? "no GlanceHUD credential stored" : $"found, {key.Length} characters");
            else
                Check("credential", key == expectedKey, key is null ? "not found" : $"read {key.Length} characters");
            var stored = new List<string>();
            foreach (var provider in ProviderInfo.All)
            {
                if (CredentialStore.ReadApiKey(provider.CredentialTarget()) is { Length: > 0 })
                    stored.Add($"{provider.Id()} ({provider.CredentialTarget()})");
            }
            Note("stored keys", stored.Count == 0 ? "none" : string.Join(", ", stored));
            var active = new ConfigStore(ConfigStore.DefaultPath).Load().Config.Provider;
            Note("active provider", $"{active.Id()} (from the config file; key in {active.CredentialTarget()})");

            // --- Tray icon ---
            using (new TrayIcon(new TrayIcon.Actions(Nothing, Nothing, Nothing, Nothing, Nothing, Nothing)))
            {
                Pump(300);
            }
            Check("tray icon", true, "created and removed");

            // --- Long answer: for looking at the "…" on the last visible line ---
            var tall = new StringBuilder();
            for (var i = 1; i <= 400; i++) tall.Append(i).Append(". ").Append(LongBody);
            var longWritten = Snapshot.Write(Sibling(reportPath, "selftest-long.png"), AppConfig.Default, tall.ToString());
            Check("long answer render", longWritten, "selftest-long.png");

            hud.Close();
        }
        catch (Exception e)
        {
            Check("self-test", false, e.ToString());
        }

        Line(failures.Count == 0 ? "RESULT: all checks passed" : $"RESULT: {failures.Count} failed: {string.Join(", ", failures)}");
        try
        {
            File.WriteAllText(reportPath, report.ToString(), new UTF8Encoding(false));
        }
        catch (Exception e)
        {
            Log.Error("Could not write the self-test report", e);
            return 2;
        }
        return failures.Count == 0 ? 0 : 1;
    }

    private static void Nothing()
    {
    }

    /// <summary>Lets the dispatcher run (rendering, posted window messages, timers) for about <paramref name="milliseconds"/>.</summary>
    private static void Pump(int milliseconds)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer(TimeSpan.FromMilliseconds(milliseconds), DispatcherPriority.Background,
            (_, _) => frame.Continue = false, Dispatcher.CurrentDispatcher);
        timer.Start();
        Dispatcher.PushFrame(frame);
        timer.Stop();
    }

    /// <summary>The same kind of grab the capturer makes (BitBlt from the screen), of one screen rectangle.</summary>
    private static Bitmap Grab(RECT rect)
    {
        var width = Math.Max(rect.Width, 1);
        var height = Math.Max(rect.Height, 1);
        var bitmap = new Bitmap(width, height, PixelFormat.Format24bppRgb);
        using var graphics = Graphics.FromImage(bitmap);
        graphics.CopyFromScreen(rect.Left, rect.Top, 0, 0, new Size(width, height), CopyPixelOperation.SourceCopy);
        return bitmap;
    }

    /// <summary>Share of sampled pixels that differ noticeably; 1 when the sizes differ.</summary>
    private static double Difference(Bitmap a, Bitmap b)
    {
        if (a.Width != b.Width || a.Height != b.Height) return 1;
        int total = 0, different = 0;
        for (var y = 0; y < a.Height; y += 2)
        {
            for (var x = 0; x < a.Width; x += 2)
            {
                var p = a.GetPixel(x, y);
                var q = b.GetPixel(x, y);
                total++;
                if (Math.Abs(p.R - q.R) + Math.Abs(p.G - q.G) + Math.Abs(p.B - q.B) > 24) different++;
            }
        }
        return total == 0 ? 0 : (double)different / total;
    }

    private static void Press(HotKeySpec spec)
    {
        const byte control = 0x11, alt = 0x12;
        var withAlt = spec.Modifiers.HasFlag(HotKeyModifiers.Alt);
        keybd_event(control, 0, 0, UIntPtr.Zero);
        if (withAlt) keybd_event(alt, 0, 0, UIntPtr.Zero);
        keybd_event((byte)spec.VirtualKey, 0, 0, UIntPtr.Zero);
        keybd_event((byte)spec.VirtualKey, 0, KEYEVENTF_KEYUP, UIntPtr.Zero);
        if (withAlt) keybd_event(alt, 0, KEYEVENTF_KEYUP, UIntPtr.Zero);
        keybd_event(control, 0, KEYEVENTF_KEYUP, UIntPtr.Zero);
    }

    private static string Sibling(string reportPath, string name) =>
        Path.Combine(Path.GetDirectoryName(Path.GetFullPath(reportPath)) ?? ".", name);

    private static void SaveNextTo(string reportPath, string name, Bitmap bitmap)
    {
        try
        {
            bitmap.Save(Sibling(reportPath, name), ImageFormat.Png);
        }
        catch (Exception e)
        {
            Log.Error($"Could not save {name}", e);
        }
    }
}
