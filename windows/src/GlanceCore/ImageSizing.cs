namespace GlanceCore;

public static class ImageSizing
{
    /// <summary>
    /// Scales a pixel size down so its longer side is at most <paramref name="maxLongEdge"/>, keeping the
    /// aspect ratio. Never upscales.
    /// </summary>
    public static (int Width, int Height) Fit(int width, int height, int maxLongEdge)
    {
        var longEdge = Math.Max(width, height);
        if (longEdge <= maxLongEdge || maxLongEdge <= 0) return (Math.Max(width, 1), Math.Max(height, 1));
        var scale = (double)maxLongEdge / longEdge;
        return (
            Math.Max(1, (int)Rounding.Round(width * scale)),
            Math.Max(1, (int)Rounding.Round(height * scale)));
    }
}
