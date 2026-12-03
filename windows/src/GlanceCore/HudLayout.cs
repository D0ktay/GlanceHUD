namespace GlanceCore;

/// <summary>Placement of the HUD window. Units are WPF device-independent pixels (the Mac app uses points).</summary>
public static class HudLayout
{
    public const double Margin = 20;
    public const double Padding = 14;
    /// <summary>Small inset so glyphs never touch the window edge when there is no box.</summary>
    public const double TextOnlyPadding = 6;
    public const double Gap = 8;

    /// <summary>
    /// Bottom-right (or, with <paramref name="left"/>, bottom-left) corner of <paramref name="workArea"/>
    /// (Windows coordinates, origin top-left), inset by <paramref name="margin"/> and shrunk if needed so the
    /// window never leaves the work area.
    /// </summary>
    public static RectD Frame(SizeD size, RectD workArea, bool left = false, double margin = Margin)
    {
        var width = Math.Min(size.Width, Math.Max(workArea.Width - 2 * margin, 0));
        var height = Math.Min(size.Height, Math.Max(workArea.Height - 2 * margin, 0));
        return new RectD(
            left ? workArea.Left + margin : workArea.Right - margin - width,
            workArea.Bottom - margin - height,
            width,
            height);
    }

    /// <summary>The body text may use up to 70% of the work-area height, minus the window chrome.</summary>
    public static double MaxBodyHeight(double visibleHeight, double chrome) =>
        Math.Max(visibleHeight * 0.7 - chrome, 40);
}
