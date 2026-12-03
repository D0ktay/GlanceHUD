using GlanceCore;

namespace GlanceCore.Tests;

/// <summary>
/// On Windows the selection already has a top-left origin (screen pixels), so the Mac tests that checked the
/// bottom-left → top-left flip become checks that the rect passes through unflipped.
/// </summary>
public class CaptureRectGeometryTests
{
    private static readonly SizeD Screen = new(1440, 900);

    [Fact]
    public void KeepsTheTopLeftOriginOfTheSelection()
    {
        var rect = CaptureRect.FromSelection(new RectD(100, 400, 400, 300), Screen);
        Assert.Equal(new CaptureRect(100, 400, 400, 300), rect);
    }

    [Fact]
    public void ASelectionFlushWithTheTopGetsYZero()
    {
        var rect = CaptureRect.FromSelection(new RectD(0, 0, 1440, 100), Screen);
        Assert.Equal(new CaptureRect(0, 0, 1440, 100), rect);
    }

    [Fact]
    public void DragDirectionDoesNotMatter()
    {
        // Dragged up-and-left: negative width/height, same region once standardized.
        var rect = CaptureRect.FromSelection(new RectD(500, 700, -400, -300), Screen);
        Assert.Equal(new CaptureRect(100, 400, 400, 300), rect);
    }

    [Fact]
    public void SelectionIsClampedToTheScreen()
    {
        var rect = CaptureRect.FromSelection(new RectD(-50, -50, 300, 400), Screen);
        // Clipped origin (0,0) size (250,350).
        Assert.Equal(new CaptureRect(0, 0, 250, 350), rect);
        var bottomRight = CaptureRect.FromSelection(new RectD(1400, 800, 200, 200), Screen);
        Assert.Equal(new CaptureRect(1400, 800, 40, 100), bottomRight);
    }

    [Fact]
    public void TinySelectionsAreRejected()
    {
        Assert.Null(CaptureRect.FromSelection(new RectD(10, 10, 5, 300), Screen));
        Assert.Null(CaptureRect.FromSelection(new RectD(10, 10, 0, 0), Screen));
        // The minimum is given in pixels; the app scales it with the monitor's DPI.
        Assert.Null(CaptureRect.FromSelection(new RectD(10, 10, 30, 30), Screen, minSize: 40));
    }

    [Fact]
    public void FractionalPixelsRoundHalfAwayFromZero()
    {
        var rect = CaptureRect.FromSelection(new RectD(10.5, 20.5, 100.5, 50.4), Screen);
        Assert.Equal(new CaptureRect(11, 21, 101, 50), rect);
    }

    [Fact]
    public void ClampKeepsRegionsInsideTheDisplay()
    {
        var rect = new CaptureRect(100, 100, 400, 300);
        Assert.Equal(rect, rect.Clamped(1440, 900));
        // Partly off a smaller display: kept part only.
        Assert.Equal(new CaptureRect(100, 100, 200, 200), rect.Clamped(300, 300));
    }

    [Fact]
    public void ClampReturnsNullWhenFullyOutside()
    {
        Assert.Null(new CaptureRect(2000, 2000, 100, 100).Clamped(1440, 900));
    }
}

public class CaptureRectConfigTests
{
    [Fact]
    public void DefaultHasNoRegion() => Assert.Null(AppConfig.Default.CaptureRect);

    [Fact]
    public void DecodesARegion()
    {
        var config = AppConfig.Decode("""{"captureRect": {"x": 10, "y": 20, "width": 300, "height": 200}}""");
        Assert.Equal(new CaptureRect(10, 20, 300, 200), config.CaptureRect);
    }

    [Fact]
    public void DropsADegenerateRegion()
    {
        Assert.Null(AppConfig.Decode("""{"captureRect": {"x": 0, "y": 0, "width": 0, "height": 200}}""").CaptureRect);
        Assert.Null(AppConfig.Decode("""{"captureRect": {"x": 0, "y": 0, "width": 10}}""").CaptureRect);
    }

    [Fact]
    public void WriteCaptureRectRoundTripsAndPreservesOtherKeys()
    {
        using var temp = new TempStore();
        temp.WriteRaw("""{"model": "mine", "fontSize": 14}""");

        temp.Store.WriteCaptureRect(new CaptureRect(5, 6, 100, 80));
        var loaded = temp.Store.Load().Config;
        Assert.Equal(new CaptureRect(5, 6, 100, 80), loaded.CaptureRect);
        Assert.Equal("mine", loaded.Model);   // untouched
        Assert.Equal(14, loaded.FontSize);    // untouched

        temp.Store.WriteCaptureRect(null);
        loaded = temp.Store.Load().Config;
        Assert.Null(loaded.CaptureRect);
        Assert.Equal("mine", loaded.Model);
    }

    [Fact]
    public void WriteCaptureRectLeavesACorruptFileUntouched()
    {
        using var temp = new TempStore();
        temp.WriteRaw("""{"apiKey": "sk-secret", broken""");
        Assert.ThrowsAny<Exception>(() => temp.Store.WriteCaptureRect(new CaptureRect(1, 2, 3, 4)));
        // The broken file is left exactly as it was, so a file-stored key is not lost.
        Assert.Equal("""{"apiKey": "sk-secret", broken""", temp.ReadRaw());
    }
}
