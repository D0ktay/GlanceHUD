using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using GlanceCore;
using static GlanceHUD.NativeMethods;

namespace GlanceHUD;

/// <summary>
/// The HUD's contents, laid out by hand like HUDWindowController.layout(): optional dark rounded box, the body
/// text (wrapped, capped at 70% of the work area, last line ending in "…"), and the footer when boxed.
/// Kept separate from the window so <c>--snapshot</c> can render it without showing anything.
/// </summary>
internal sealed class HudView : Canvas
{
    /// <summary>Cascadia Mono ships with Windows 11 and Windows Terminal; Consolas is on every Windows.</summary>
    public static readonly FontFamily Monospace = new("Cascadia Mono, Consolas");

    private readonly Border _box = new()
    {
        CornerRadius = new CornerRadius(12),
        BorderThickness = new Thickness(1),
        Background = Frozen(Gray(0.07, 0.84)),
        BorderBrush = Frozen(Gray(1, 0.10)),
    };

    private readonly TextBlock _body = new()
    {
        TextWrapping = TextWrapping.Wrap,
        // No TextTrimming: with a fixed height WPF drops a last line that misses fitting by a rounding error and
        // adds no "…" when the cut falls between paragraphs. FitBody shortens the text itself instead.
        TextTrimming = TextTrimming.None,
        LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
        FontFamily = Monospace,
    };

    private readonly TextBlock _footer = new()
    {
        TextWrapping = TextWrapping.NoWrap,
        TextTrimming = TextTrimming.CharacterEllipsis,
        FontFamily = Monospace,
        Foreground = Frozen(Gray(0.55, 1)),
    };

    public HudView()
    {
        IsHitTestVisible = false;
        SnapsToDevicePixels = true;
        UseLayoutRounding = true;
        Children.Add(_box);
        Children.Add(_body);
        Children.Add(_footer);
    }

    /// <summary>
    /// Fills in the text and styles and returns the window frame in DIPs (same space as <paramref name="workArea"/>).
    /// <paramref name="scale"/> is the monitor's DPI / 96.
    /// </summary>
    public RectD Layout(AppConfig config, HudContent content, RectD workArea, double scale)
    {
        var boxed = config.ShowBox;
        var padding = boxed ? HudLayout.Padding : HudLayout.TextOnlyPadding;
        // Measure at the width the window will really get, or a hudWidth wider than the screen would re-wrap
        // the text into more lines than were measured and cut off the last one.
        var windowWidth = Math.Min(config.HudWidth, workArea.Width - 2 * HudLayout.Margin);
        var maxTextWidth = Math.Max(windowWidth - 2 * padding, 1);

        _body.FontSize = config.FontSize;
        _body.LineHeight = WholePixelLineHeight(config.FontSize, scale);
        _body.Foreground = BodyBrush(config, content, boxed);

        _footer.Visibility = boxed ? Visibility.Visible : Visibility.Collapsed;
        _footer.FontSize = Math.Max(config.FontSize - 3, Math.Min(9, config.FontSize));
        _footer.Text = content.Footer;

        var footerHeight = 0.0;
        if (boxed)
        {
            _footer.Width = double.NaN;
            _footer.Height = double.NaN;
            _footer.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            footerHeight = Math.Ceiling(_footer.DesiredSize.Height);
        }
        var chrome = 2 * padding + (boxed ? HudLayout.Gap + footerHeight : 0);

        _body.Width = double.NaN;
        _body.Height = double.NaN;
        var bodyHeight = FitBody(content.Body, maxTextWidth, HudLayout.MaxBodyHeight(workArea.Height, chrome));

        // Fixed width: hugging the text made it slide sideways while the first line streamed in, and with a
        // transparent background the unused width is invisible anyway.
        var frame = HudLayout.Frame(new SizeD(windowWidth, bodyHeight + chrome), workArea, config.HudOnLeft);
        var innerWidth = Math.Max(frame.Width - 2 * padding, 0);
        var bodyBoxHeight = Math.Max(frame.Height - chrome, 0);

        Width = frame.Width;
        Height = frame.Height;
        _box.Visibility = boxed ? Visibility.Visible : Visibility.Collapsed;
        _box.Width = frame.Width;
        _box.Height = frame.Height;
        SetLeft(_box, 0);
        SetTop(_box, 0);

        _body.Width = innerWidth;
        _body.Height = bodyBoxHeight;
        SetLeft(_body, padding);
        SetTop(_body, padding);

        _footer.Width = innerWidth;
        _footer.Height = footerHeight;
        SetLeft(_footer, padding);
        SetTop(_footer, padding + bodyBoxHeight + (boxed ? HudLayout.Gap : 0));
        return frame;
    }

    /// <summary>
    /// Puts <paramref name="text"/> into the body, or, when it is taller than <paramref name="maxHeight"/>, the
    /// longest beginning of it that fits with "…" at the end. Returns the height the body then needs.
    /// </summary>
    private double FitBody(string text, double width, double maxHeight)
    {
        double Measure(string candidate)
        {
            _body.Text = candidate;
            _body.Measure(new Size(width, double.PositiveInfinity));
            return Math.Ceiling(_body.DesiredSize.Height);
        }

        var full = Measure(text);
        if (full <= maxHeight) return full;

        // Longest prefix that still fits once "…" is added; height only grows with length, so bisect.
        int low = 0, high = text.Length;
        while (low < high)
        {
            var middle = (low + high + 1) / 2;
            if (Measure(Shortened(text, middle)) <= maxHeight) low = middle;
            else high = middle - 1;
        }
        return Math.Min(Measure(Shortened(text, low)), maxHeight);
    }

    private static string Shortened(string text, int length)
    {
        // Never cut a surrogate pair in half.
        if (length > 0 && length < text.Length && char.IsHighSurrogate(text[length - 1])) length--;
        return text[..length].TrimEnd() + "…";
    }

    /// <summary>
    /// The font's line height rounded up to whole device pixels. Left to itself WPF measures lines at their
    /// fractional height but draws them pixel-snapped, so the measured height came out short of the drawn text.
    /// </summary>
    private static double WholePixelLineHeight(double fontSize, double scale)
    {
        scale = scale > 0 ? scale : 1;
        return Math.Ceiling(fontSize * Monospace.LineSpacing * scale - 0.01) / scale;
    }

    /// <summary>Light text on the dark box, or (without the box) plain see-through gray that stays out of the way.</summary>
    private static Brush BodyBrush(AppConfig config, HudContent content, bool boxed) => Frozen(boxed
        ? Gray(content.IsPlaceholder ? 0.62 : 0.93, 1)
        : Gray(config.TextGray, config.TextOpacity * (content.IsPlaceholder ? 0.7 : 1)));

    /// <summary>The Mac's <c>NSColor(calibratedWhite:alpha:)</c> as an sRGB gray.</summary>
    public static Color Gray(double white, double alpha)
    {
        var level = (byte)Math.Round(Math.Clamp(white, 0, 1) * 255, MidpointRounding.AwayFromZero);
        var a = (byte)Math.Round(Math.Clamp(alpha, 0, 1) * 255, MidpointRounding.AwayFromZero);
        return Color.FromArgb(a, level, level, level);
    }

    private static SolidColorBrush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}

/// <summary>
/// Borderless, transparent window that floats over everything, never takes focus, lets clicks fall through,
/// has no taskbar button, is left out of Alt+Tab, and asks Windows to leave it out of screen captures.
/// <para>
/// Uses WPF's own per-pixel transparency (AllowsTransparency → a WS_EX_LAYERED window). SetWindowDisplayAffinity's
/// documented requirements are a top-level window owned by the calling process with DWM composition on (always on
/// since Windows 8); it lists no exclusion for layered windows.
/// </para>
/// </summary>
internal sealed class HudWindow : Window, IHudDisplaying
{
    private readonly HudView _view = new();
    private readonly Func<AppConfig> _style;
    private readonly IntPtr _hwnd;
    private HudContent _content = HudContent.Empty;
    private bool _relayoutQueued;

    public HudWindow(Func<AppConfig> style)
    {
        _style = style;
        Title = "GlanceHUD";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        Focusable = false;
        IsHitTestVisible = false;
        WindowStartupLocation = WindowStartupLocation.Manual;
        // Created on the primary monitor, so WPF uses that monitor's DPI from the start.
        Left = 0;
        Top = 0;
        Width = 1;
        Height = 1;
        Content = _view;

        SourceInitialized += (_, _) => ConfigureNativeWindow();
        // Creates the HWND now (without showing it), so the styles and capture exclusion are in place before
        // the first frame is ever drawn.
        _hwnd = new WindowInteropHelper(this).EnsureHandle();
    }

    public void Render(HudContent content)
    {
        _content = content;
        Relayout();
    }

    /// <summary>Lays the current content out again after a style change (e.g. a new font size or corner).</summary>
    public void Restyle() => Relayout();

    public void SetVisible(bool visible)
    {
        if (visible)
        {
            Relayout();
            // Show() with ShowActivated = false is ShowWindow(SW_SHOWNA): visible, but focus stays where it was.
            if (!IsVisible) Show();
            // Re-assert topmost, in case another topmost window came up since.
            SetWindowPos(_hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_NOOWNERZORDER);
        }
        else
        {
            Hide();
        }
    }

    private void ConfigureNativeWindow()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        // WS_EX_LAYERED is already set by WPF for AllowsTransparency; TRANSPARENT makes the layered window
        // click-through, NOACTIVATE keeps it from taking focus, TOOLWINDOW keeps it out of Alt+Tab.
        var exStyle = GetWindowLong(hwnd, GWL_EXSTYLE);
        SetWindowLong(hwnd, GWL_EXSTYLE,
            exStyle | WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW);

        // The counterpart of NSWindow.sharingType = .none. WDA_EXCLUDEFROMCAPTURE needs Windows 10 2004; older
        // versions treat it as WDA_MONITOR, and WDA_MONITOR is the fallback if the call fails outright.
        if (!SetWindowDisplayAffinity(hwnd, WDA_EXCLUDEFROMCAPTURE))
        {
            var error = Marshal.GetLastPInvokeError();
            if (!SetWindowDisplayAffinity(hwnd, WDA_MONITOR))
                Log.Error($"SetWindowDisplayAffinity failed (EXCLUDEFROMCAPTURE error {error}, MONITOR error {Marshal.GetLastPInvokeError()})");
            else
                Log.Info($"SetWindowDisplayAffinity(WDA_EXCLUDEFROMCAPTURE) failed with error {error}; using WDA_MONITOR");
        }

        HwndSource.FromHwnd(hwnd)?.AddHook(WndProc);
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        switch (msg)
        {
            case WM_MOUSEACTIVATE:
                handled = true;
                return new IntPtr(MA_NOACTIVATE);
            case WM_DISPLAYCHANGE:
            case WM_DPICHANGED:
            case WM_SETTINGCHANGE when wParam.ToInt64() == SPI_SETWORKAREA:
                // Resolution, scaling or taskbar changed: put the HUD back in its corner (after WPF's own handling).
                QueueRelayout();
                break;
        }
        return IntPtr.Zero;
    }

    private void QueueRelayout()
    {
        if (_relayoutQueued) return;
        _relayoutQueued = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            _relayoutQueued = false;
            Relayout();
        });
    }

    private void Relayout()
    {
        var screen = PrimaryScreen.Get();
        var frame = _view.Layout(_style(), _content, screen.WorkAreaDip, screen.Scale);
        Width = frame.Width;
        Height = frame.Height;
        // Position in physical pixels; the primary monitor's origin is (0, 0), so DIP × scale is exact.
        var x = (int)Math.Round(frame.X * screen.Scale, MidpointRounding.AwayFromZero);
        var y = (int)Math.Round(frame.Y * screen.Scale, MidpointRounding.AwayFromZero);
        SetWindowPos(_hwnd, HWND_TOPMOST, x, y, 0, 0, SWP_NOSIZE | SWP_NOACTIVATE | SWP_NOOWNERZORDER);
    }
}
