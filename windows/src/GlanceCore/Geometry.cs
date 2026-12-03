namespace GlanceCore;

/// <summary>A width and height. Plain doubles, so Core needs neither WPF nor System.Drawing.</summary>
public readonly record struct SizeD(double Width, double Height);

/// <summary>
/// An axis-aligned rectangle in Windows screen orientation: origin at the TOP-left, Y grows downwards.
/// A negative width or height is allowed (a drag up and to the left) until <see cref="Standardized"/>.
/// </summary>
public readonly record struct RectD(double X, double Y, double Width, double Height)
{
    public double Left => X;
    public double Top => Y;
    public double Right => X + Width;
    public double Bottom => Y + Height;
    public bool IsEmpty => Width <= 0 || Height <= 0;

    /// <summary>The same area with a non-negative width and height (like CGRect.standardized).</summary>
    public RectD Standardized()
    {
        var x = Width < 0 ? X + Width : X;
        var y = Height < 0 ? Y + Height : Y;
        return new RectD(x, y, Math.Abs(Width), Math.Abs(Height));
    }

    /// <summary>The overlapping part of two rectangles; an empty rect at the origin when they do not overlap.</summary>
    public RectD Intersect(RectD other)
    {
        var a = Standardized();
        var b = other.Standardized();
        var left = Math.Max(a.Left, b.Left);
        var top = Math.Max(a.Top, b.Top);
        var right = Math.Min(a.Right, b.Right);
        var bottom = Math.Min(a.Bottom, b.Bottom);
        if (right <= left || bottom <= top) return default;
        return new RectD(left, top, right - left, bottom - top);
    }

    /// <summary>True when <paramref name="inner"/> lies entirely inside this rectangle.</summary>
    public bool Contains(RectD inner) =>
        inner.Left >= Left && inner.Top >= Top && inner.Right <= Right && inner.Bottom <= Bottom;
}
