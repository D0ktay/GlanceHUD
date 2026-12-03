namespace GlanceCore;

/// <summary>
/// A sub-region of the primary monitor to capture instead of the whole screen.
/// On Windows the unit is PHYSICAL PIXELS of the primary monitor, origin at its top-left corner — the
/// space the GDI capture works in. (The macOS app stores points; a config file copied between the two
/// would select a different region, so each platform keeps its own.)
/// </summary>
public sealed record CaptureRect(double X, double Y, double Width, double Height)
{
    public RectD ToRect() => new(X, Y, Width, Height);

    /// <summary>
    /// Turns a rectangle the user dragged (pixels, top-left origin, either drag direction) into a
    /// CaptureRect clamped to the screen. Returns null for a selection smaller than <paramref name="minSize"/>
    /// on either side — a stray click, treated as "nothing selected".
    /// </summary>
    public static CaptureRect? FromSelection(RectD selection, SizeD screenSize, double minSize = 20)
    {
        var clamped = selection.Standardized().Intersect(new RectD(0, 0, screenSize.Width, screenSize.Height));
        if (clamped.Width < minSize || clamped.Height < minSize) return null;
        return new CaptureRect(
            Rounding.Round(clamped.X),
            Rounding.Round(clamped.Y),
            Rounding.Round(clamped.Width),
            Rounding.Round(clamped.Height));
    }

    /// <summary>
    /// The part of this rect that lies inside a <paramref name="width"/>×<paramref name="height"/> screen, or
    /// null if it falls outside or is degenerate — e.g. the resolution or scaling changed since calibration.
    /// </summary>
    public CaptureRect? Clamped(double width, double height)
    {
        var clipped = ToRect().Intersect(new RectD(0, 0, width, height));
        if (clipped.Width < 1 || clipped.Height < 1) return null;
        return new CaptureRect(clipped.X, clipped.Y, clipped.Width, clipped.Height);
    }
}

internal static class Rounding
{
    /// <summary>Swift's <c>rounded()</c>: halves go away from zero. (Math.Round alone would round 2.5 to 2.)</summary>
    public static double Round(double value) => Math.Round(value, MidpointRounding.AwayFromZero);
}
