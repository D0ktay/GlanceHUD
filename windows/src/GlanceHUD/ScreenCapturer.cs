using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using GlanceCore;

namespace GlanceHUD;

/// <summary>
/// Grabs the primary monitor with GDI (BitBlt via Graphics.CopyFromScreen), in physical pixels and without the
/// mouse cursor. Windows that asked to be excluded from capture (the HUD) are left out by Windows itself.
/// Runs on the thread pool with a 15-second limit, like the Mac capturer.
/// </summary>
internal sealed class ScreenCapturer : IScreenCapturing
{
    /// <summary>The HUD stays hidden while capturing, so a stalled capture must end in a visible error.</summary>
    private const int TimeoutSeconds = 15;

    public Task<byte[]> CaptureJpegAsync(int maxLongEdge, double quality, CaptureRect? cropRect,
        CancellationToken cancellationToken = default) =>
        TimeoutGuard.RunAsync(
            TimeoutSeconds,
            new GlanceError.CaptureFailed(UIText.CaptureTimedOut(TimeoutSeconds)),
            _ => Task.FromResult(Capture(maxLongEdge, quality, cropRect)));

    private static byte[] Capture(int maxLongEdge, double quality, CaptureRect? cropRect)
    {
        try
        {
            var screen = PrimaryScreen.Get();
            var screenWidth = screen.Bounds.Width;
            var screenHeight = screen.Bounds.Height;
            if (screenWidth <= 0 || screenHeight <= 0) throw new GlanceException(new GlanceError.CaptureFailed("ekran bulunamadı"));

            // A calibrated region crops the capture; without one (or if it no longer fits the monitor, e.g. after
            // a resolution change) the whole monitor is captured.
            int x = 0, y = 0, width = screenWidth, height = screenHeight;
            if (cropRect?.Clamped(screenWidth, screenHeight) is { } crop)
            {
                x = Math.Clamp(RoundToInt(crop.X), 0, screenWidth - 1);
                y = Math.Clamp(RoundToInt(crop.Y), 0, screenHeight - 1);
                width = Math.Clamp(RoundToInt(crop.Width), 1, screenWidth - x);
                height = Math.Clamp(RoundToInt(crop.Height), 1, screenHeight - y);
            }

            using var captured = new Bitmap(width, height, PixelFormat.Format24bppRgb);
            using (var graphics = Graphics.FromImage(captured))
            {
                // Plain SRCCOPY: the desktop compositor already hands back the composed screen, layered windows
                // included. CopyFromScreen rejects SourceCopy | CaptureBlt as an invalid enum value.
                graphics.CopyFromScreen(screen.Bounds.Left + x, screen.Bounds.Top + y, 0, 0, new Size(width, height),
                    CopyPixelOperation.SourceCopy);
            }

            var (targetWidth, targetHeight) = ImageSizing.Fit(width, height, maxLongEdge);
            if (targetWidth == width && targetHeight == height) return EncodeJpeg(captured, quality);

            using var scaled = new Bitmap(targetWidth, targetHeight, PixelFormat.Format24bppRgb);
            using (var graphics = Graphics.FromImage(scaled))
            using (var attributes = new ImageAttributes())
            {
                graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
                graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
                graphics.CompositingQuality = CompositingQuality.HighQuality;
                graphics.SmoothingMode = SmoothingMode.HighQuality;
                // Without this the bicubic filter darkens the outermost pixels.
                attributes.SetWrapMode(WrapMode.TileFlipXY);
                graphics.DrawImage(captured, new Rectangle(0, 0, targetWidth, targetHeight),
                    0, 0, width, height, GraphicsUnit.Pixel, attributes);
            }
            return EncodeJpeg(scaled, quality);
        }
        catch (GlanceException)
        {
            throw;
        }
        catch (Exception e)
        {
            throw new GlanceException(new GlanceError.CaptureFailed(e.Message));
        }
    }

    private static byte[] EncodeJpeg(Bitmap image, double quality)
    {
        var codec = ImageCodecInfo.GetImageEncoders().FirstOrDefault(c => c.FormatID == ImageFormat.Jpeg.Guid)
            ?? throw new GlanceException(new GlanceError.CaptureFailed("JPEG kodlayıcı açılamadı"));
        using var parameters = new EncoderParameters(1);
        parameters.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality,
            (long)Math.Round(Math.Clamp(quality, 0, 1) * 100, MidpointRounding.AwayFromZero));
        using var output = new MemoryStream();
        image.Save(output, codec, parameters);
        return output.ToArray();
    }

    private static int RoundToInt(double value) => (int)Math.Round(value, MidpointRounding.AwayFromZero);
}
