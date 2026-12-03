using System;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using GlanceCore;

namespace GlanceHUD;

/// <summary>
/// <c>GlanceHUD --snapshot out.png</c>: renders the sample HUD with the default settings once over a dark and once
/// over a white background (stacked, dark on top as in the Mac snapshot) and exits. No window is shown.
/// </summary>
internal static class Snapshot
{
    private const string SampleBody = """
        Ekrandaki hata: "let" ile tanımlanan dizi değiştirilmeye çalışılıyor.

        Çözüm:
        - 12. satırda "let items" yerine "var items" yazın.
        - Ya da yeni bir dizi oluşturun:
            let updated = items + [newItem]

        Sonra yeniden derleyin.
        """;

    public static bool Write(string path) => Write(path, AppConfig.Default, SampleBody);

    /// <summary>The same picture for any settings and text (the self-test renders a very long answer with it).</summary>
    public static bool Write(string path, AppConfig config, string body)
    {
        try
        {
            var screen = PrimaryScreen.Get();
            var scale = Math.Max(screen.Scale, 1);
            var view = new HudView();
            var content = new HudContent(HudPhase.Done, body, UIText.FooterDone(config.Model));
            var frame = view.Layout(config, content, screen.WorkAreaDip, scale);
            var size = new Size(frame.Width, frame.Height);
            view.Measure(size);
            view.Arrange(new Rect(size));
            view.UpdateLayout();

            var hud = new RenderTargetBitmap(Pixels(size.Width, scale), Pixels(size.Height, scale),
                96 * scale, 96 * scale, PixelFormats.Pbgra32);
            hud.Render(view);

            const double inset = 20;
            var tile = new Size(size.Width + 2 * inset, size.Height + 2 * inset);
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                var shades = new[] { 0.16, 1.0 };
                for (var i = 0; i < shades.Length; i++)
                {
                    var top = i * tile.Height;
                    dc.DrawRectangle(new SolidColorBrush(HudView.Gray(shades[i], 1)), null,
                        new Rect(0, top, tile.Width, tile.Height));
                    dc.DrawImage(hud, new Rect(inset, top + inset, size.Width, size.Height));
                }
            }

            var image = new RenderTargetBitmap(Pixels(tile.Width, scale), Pixels(tile.Height * 2, scale),
                96 * scale, 96 * scale, PixelFormats.Pbgra32);
            image.Render(visual);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(image));
            using var file = File.Create(path);
            encoder.Save(file);
            return true;
        }
        catch (Exception e)
        {
            Log.Error("Snapshot failed", e);
            Console.Error.WriteLine(e.Message);
            return false;
        }
    }

    private static int Pixels(double dips, double scale) => Math.Max(1, (int)Math.Ceiling(dips * scale));
}
