using GlanceCore;

namespace GlanceCore.Tests;

/// <summary>JPEG encoding is a GDI+ call in the Windows app, so only the sizing math is tested here.</summary>
public class ImageTests
{
    [Fact]
    public void DownscalesLongEdgeKeepingAspect()
    {
        Assert.Equal((2048, 1280), ImageSizing.Fit(2880, 1800, 2048));
        Assert.Equal((1280, 2048), ImageSizing.Fit(1800, 2880, 2048));
        Assert.Equal((2048, 576), ImageSizing.Fit(5120, 1440, 2048));
    }

    [Fact]
    public void NeverUpscales()
    {
        Assert.Equal((1440, 900), ImageSizing.Fit(1440, 900, 2048));
        Assert.Equal((2048, 1000), ImageSizing.Fit(2048, 1000, 2048));
    }

    [Fact]
    public void HalvesRoundUpLikeSwift()
    {
        // 5 × (2048 / 4096) = 2.5 → 3; Math.Round's default (banker's) rounding would give 2.
        Assert.Equal((2048, 3), ImageSizing.Fit(4096, 5, 2048));
        Assert.Equal((2048, 1), ImageSizing.Fit(4096, 1, 2048));
    }
}

/// <summary>
/// Windows coordinates have their origin at the top-left, so "bottom" is the work area's Bottom edge
/// (the Mac tests check minY in a bottom-left system).
/// </summary>
public class HudLayoutTests
{
    // A 1440×900 screen with a 40 px taskbar at the bottom.
    private static readonly RectD WorkArea = new(0, 0, 1440, 860);

    [Fact]
    public void SitsInBottomRightCorner()
    {
        var frame = HudLayout.Frame(new SizeD(480, 120), WorkArea);
        Assert.Equal(new RectD(1440 - 20 - 480, 860 - 20 - 120, 480, 120), frame);
    }

    [Fact]
    public void RespectsOffsetScreensAndTaskbar()
    {
        var secondary = new RectD(-1920, 80, 1920, 1000);
        var frame = HudLayout.Frame(new SizeD(400, 100), secondary);
        Assert.Equal(secondary.Right - 20, frame.Right);
        Assert.Equal(secondary.Bottom - 20, frame.Bottom);
        // A taskbar on top moves the work area's top down, not the HUD.
        var topTaskbar = new RectD(0, 48, 1440, 852);
        Assert.Equal(900 - 20 - 100, HudLayout.Frame(new SizeD(400, 100), topTaskbar).Top);
    }

    [Fact]
    public void NeverLeavesTheVisibleArea()
    {
        var frame = HudLayout.Frame(new SizeD(5000, 5000), WorkArea);
        Assert.True(WorkArea.Contains(frame));
        Assert.Equal(1400, frame.Width);
        Assert.Equal(820, frame.Height);
    }

    [Fact]
    public void CanSitInBottomLeftCorner()
    {
        var frame = HudLayout.Frame(new SizeD(480, 120), WorkArea, left: true);
        Assert.Equal(new RectD(20, 860 - 20 - 120, 480, 120), frame);
        var secondary = new RectD(-1920, 80, 1920, 1000);
        Assert.Equal(-1900, HudLayout.Frame(new SizeD(400, 100), secondary, left: true).Left);
    }

    [Fact]
    public void CornerChoiceDefaultsToRightAndIsSaved()
    {
        Assert.False(AppConfig.Default.HudOnLeft);
        using var temp = new TempStore();
        temp.Store.WriteFontSize(7.5);
        temp.Store.WriteHudOnLeft(true);
        Assert.True(temp.Store.Load().Config.HudOnLeft);
        Assert.Equal(7.5, temp.Store.Load().Config.FontSize);
        temp.Store.WriteHudOnLeft(false);
        Assert.False(temp.Store.Load().Config.HudOnLeft);
    }

    [Fact]
    public void BodyHeightIsCappedButNeverTiny()
    {
        Assert.Equal(650, HudLayout.MaxBodyHeight(1000, 50));
        Assert.Equal(40, HudLayout.MaxBodyHeight(10, 50));
    }
}

/// <summary>
/// The Mac tests also covered conflicts with macOS system shortcuts (com.apple.symbolichotkeys); Windows has no
/// such table — a taken hotkey simply fails to register and is reported at startup — so those are not ported.
/// </summary>
public class HotKeyTests
{
    private const HotKeyModifiers ControlAlt = HotKeyModifiers.Control | HotKeyModifiers.Alt;

    [Fact]
    public void BindingsMatchSpec()
    {
        Assert.Equal(0x49u, HotKeySpec.Trigger.VirtualKey); // 'I'
        Assert.Equal(HotKeyModifiers.Control, HotKeySpec.Trigger.Modifiers);
        Assert.Equal("Ctrl+I", HotKeySpec.Trigger.Label);
        // The Turkish-Q "İ/i" key is found by its physical position (scancode 0x28) at startup.
        Assert.Equal(0u, HotKeySpec.TriggerAlternate.VirtualKey);
        Assert.Equal(0x28u, HotKeySpec.TriggerAlternate.ScanCode);
        Assert.Equal(HotKeyModifiers.Control, HotKeySpec.TriggerAlternate.Modifiers);
        Assert.Equal("Ctrl+İ", HotKeySpec.TriggerAlternate.Label);
        // VK_OEM_COMMA is whichever key types "," on the active layout (on Turkish-Q not the "ö" key).
        Assert.Equal(0xBCu, HotKeySpec.Toggle.VirtualKey);
        Assert.Equal(HotKeyModifiers.Control, HotKeySpec.Toggle.Modifiers);
        Assert.Equal("Ctrl+,", HotKeySpec.Toggle.Label);
        Assert.Equal(0x26u, HotKeySpec.FontLarger.VirtualKey);
        Assert.Equal(0x28u, HotKeySpec.FontSmaller.VirtualKey);
        Assert.Equal(0x25u, HotKeySpec.FontReset.VirtualKey);
        foreach (var spec in new[] { HotKeySpec.FontLarger, HotKeySpec.FontSmaller, HotKeySpec.FontReset })
            Assert.Equal(ControlAlt, spec.Modifiers);
        Assert.Equal("Ctrl+Alt+↑", HotKeySpec.FontLarger.Label);
        Assert.Equal("Ctrl+Alt+↓", HotKeySpec.FontSmaller.Label);
        Assert.Equal("Ctrl+Alt+←", HotKeySpec.FontReset.Label);
        Assert.Equal(0x4Bu, HotKeySpec.Quit.VirtualKey);
        Assert.Equal(ControlAlt, HotKeySpec.Quit.Modifiers);
        Assert.Equal("Ctrl+Alt+K", HotKeySpec.Quit.Label);
        Assert.Equal(0x27u, HotKeySpec.CornerToggle.VirtualKey);
        Assert.Equal(ControlAlt, HotKeySpec.CornerToggle.Modifiers);
        Assert.Equal("Ctrl+Alt+→", HotKeySpec.CornerToggle.Label);
        Assert.Equal(
            [
                HotKeySpec.Trigger, HotKeySpec.TriggerAlternate, HotKeySpec.Toggle, HotKeySpec.FontLarger,
                HotKeySpec.FontSmaller, HotKeySpec.FontReset, HotKeySpec.CornerToggle, HotKeySpec.Quit,
            ],
            HotKeySpec.All);
        // RegisterHotKey's MOD_ALT / MOD_CONTROL values.
        Assert.Equal(0x1u, (uint)HotKeyModifiers.Alt);
        Assert.Equal(0x2u, (uint)HotKeyModifiers.Control);
    }

    [Fact]
    public void UserFacingTextNamesTheCurrentShortcuts()
    {
        Assert.Contains("Ctrl+I", UIText.Ready);
        Assert.Contains("Ctrl+I", UIText.NoResponseYet);
        Assert.Contains("Ctrl+I", UIText.MenuTrigger);
        Assert.Contains("Ctrl+,", UIText.FooterNotice);
        Assert.DoesNotContain("⌃", UIText.Ready);
        Assert.DoesNotContain("⌃", UIText.FooterNotice);
    }

    [Fact]
    public void MissingKeyTextExplainsCredentialManager()
    {
        var claude = UIText.MissingApiKey(Provider.Claude);
        Assert.StartsWith("Claude API anahtarı bulunamadı.", claude);
        Assert.Contains("cmdkey /generic:GlanceHUD /user:anthropic-api-key /pass", claude);
        Assert.Contains("\"apiKey\"", claude);
        Assert.DoesNotContain("security add-generic-password", claude);

        var openAI = UIText.MissingApiKey(Provider.OpenAI);
        Assert.StartsWith("ChatGPT API anahtarı bulunamadı.", openAI);
        Assert.Contains("cmdkey /generic:GlanceHUD-OpenAI /user:openai-api-key /pass", openAI);
        Assert.Contains("\"openaiApiKey\"", openAI);

        var gemini = UIText.MissingApiKey(Provider.Gemini);
        Assert.StartsWith("Gemini API anahtarı bulunamadı.", gemini);
        Assert.Contains("cmdkey /generic:GlanceHUD-Gemini /user:gemini-api-key /pass", gemini);
        Assert.Contains("\"geminiApiKey\"", gemini);
    }

    [Fact]
    public void AlternateTriggerUsesTheResolvedKey()
    {
        // US layout: scancode 0x28 is the ' key (VK_OEM_7), a key of its own.
        var alternate = HotKeyPlan.Alternate(0xDE);
        Assert.NotNull(alternate);
        Assert.Equal(0xDEu, alternate.VirtualKey);
        Assert.Equal(HotKeyModifiers.Control, alternate.Modifiers);
        Assert.Equal("Ctrl+İ", alternate.Label);
    }

    [Fact]
    public void AlternateTriggerIsSkippedWhenItWouldDuplicateAnotherKey()
    {
        Assert.Null(HotKeyPlan.Alternate(0));                       // no key at that position
        Assert.Null(HotKeyPlan.Alternate(HotKeySpec.VkI));          // already Ctrl+I
        Assert.Null(HotKeyPlan.Alternate(HotKeySpec.VkOemComma));   // already Ctrl+,
        // Same key as a Ctrl+Alt hotkey but with Ctrl only: a different combination, so it is kept.
        Assert.NotNull(HotKeyPlan.Alternate(HotKeySpec.VkK));
    }
}
