using System.Text.Json;
using System.Text.Json.Nodes;

namespace GlanceCore;

/// <summary>
/// User-editable settings, stored as JSON in %APPDATA%\GlanceHUD\config.json.
/// Every field is optional in the file; missing, mistyped or out-of-range values fall back to defaults.
/// </summary>
public sealed record AppConfig
{
    /// <summary>Which API answers. Unknown values in the file fall back to Claude.</summary>
    public Provider Provider { get; init; } = Provider.Claude;
    /// <summary>Follows <see cref="Provider"/>: empty, or another provider's model, becomes the provider's default (see <see cref="Sanitized"/>).</summary>
    public string Model { get; init; } = Provider.Claude.DefaultModel();
    /// <summary>
    /// One scale (<c>low</c> … <c>max</c>) for every provider; each maps it to what its model accepts.
    /// An empty string leaves it out of the request.
    /// </summary>
    public string Effort { get; init; } = "low";
    public int MaxTokens { get; init; } = 16_000;
    public string Prompt { get; init; } = DefaultPrompt;
    /// <summary>Show answers (and errors) by themselves as they arrive. Off by default: they wait for Ctrl+,.</summary>
    public bool AutoShow { get; init; }
    /// <summary>With <see cref="AutoShow"/>, seconds after a finished answer before it hides itself; 0 turns auto-hide off.</summary>
    public double AutoHideSeconds { get; init; } = 10;
    public int MaxImageLongEdge { get; init; } = 2048;
    public double JpegQuality { get; init; } = 0.85;
    /// <summary>Widest the text may run before it wraps (device-independent pixels).</summary>
    public double HudWidth { get; init; } = 480;
    public double FontSize { get; init; } = 11;
    /// <summary>Without the box: gray level of the text, 0 = black … 1 = white.</summary>
    public double TextGray { get; init; } = 0.5;
    /// <summary>Without the box: opacity of the text, low enough that it does not draw the eye.</summary>
    public double TextOpacity { get; init; } = 0.7;
    /// <summary>Draw the dark rounded box and footer line; off by default, showing only the answer text.</summary>
    public bool ShowBox { get; init; }
    /// <summary>On Windows: the notification-area (tray) icon.</summary>
    public bool ShowMenuBarIcon { get; init; } = true;
    /// <summary>Show the text in the bottom-left corner instead of the bottom-right. Flipped with Ctrl+Alt+→.</summary>
    public bool HudOnLeft { get; init; }
    /// <summary>
    /// Capture only this sub-region of the primary monitor instead of the whole screen; null = whole screen.
    /// Set by the calibration overlay, not meant to be hand-edited.
    /// </summary>
    public CaptureRect? CaptureRect { get; init; }
    /// <summary>
    /// Last-resort key sources, one per provider so a key never goes to the wrong company; the environment and
    /// Credential Manager are checked first. <see cref="ApiKey"/> is Claude's.
    /// </summary>
    public string? ApiKey { get; init; }
    public string? OpenAIApiKey { get; init; }
    public string? GeminiApiKey { get; init; }

    public const string DefaultPrompt =
        "Bu ekran görüntüsüne bak. Ekranda üzerinde çalıştığım asıl soruyu ya da işi bul ve en yararlı yanıtı kısa ve net ver.";

    public const double FontSizeMin = 6;
    public const double FontSizeMax = 32;
    /// <summary>The size Ctrl+Alt+← returns to: the user's own setting, not the 11 default for new installs.</summary>
    public const double BaseFontSize = 9.0;
    /// <summary>How much one press of the font-size hotkeys changes the size.</summary>
    public const double FontSizeStep = 0.5;

    public static readonly IReadOnlySet<string> AllowedEfforts =
        new HashSet<string>(StringComparer.Ordinal) { "low", "medium", "high", "xhigh", "max" };

    public static AppConfig Default { get; } = new();

    /// <summary>
    /// <paramref name="current"/> moved <paramref name="steps"/> notches along the half-point grid, kept inside the
    /// allowed range. An off-grid size first snaps to the nearest notch in the direction of travel.
    /// </summary>
    public static double SteppedFontSize(double current, int steps)
    {
        var notch = current / FontSizeStep;
        var baseNotch = steps > 0 ? Math.Floor(notch + 1e-9) : Math.Ceiling(notch - 1e-9);
        return Math.Clamp((baseNotch + steps) * FontSizeStep, FontSizeMin, FontSizeMax);
    }

    /// <summary>
    /// Lenient decode: each field is read on its own, and a missing, null or mistyped one keeps its default.
    /// Throws only when the text is not JSON or the top level is not an object.
    /// </summary>
    public static AppConfig Decode(ReadOnlySpan<byte> utf8Json)
    {
        using var document = JsonDocument.Parse(JsonText.WithoutBom(utf8Json).ToArray());
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
            throw new JsonException("The settings file must contain a JSON object.");

        var d = Default;
        var config = new AppConfig
        {
            Provider = ProviderInfo.Parse(ReadString(root, "provider")) ?? d.Provider,
            Model = ReadString(root, "model") ?? d.Model,
            Effort = ReadString(root, "effort") ?? d.Effort,
            MaxTokens = ReadInt(root, "maxTokens") ?? d.MaxTokens,
            Prompt = ReadString(root, "prompt") ?? d.Prompt,
            AutoShow = ReadBool(root, "autoShow") ?? d.AutoShow,
            AutoHideSeconds = ReadDouble(root, "autoHideSeconds") ?? d.AutoHideSeconds,
            MaxImageLongEdge = ReadInt(root, "maxImageLongEdge") ?? d.MaxImageLongEdge,
            JpegQuality = ReadDouble(root, "jpegQuality") ?? d.JpegQuality,
            HudWidth = ReadDouble(root, "hudWidth") ?? d.HudWidth,
            FontSize = ReadDouble(root, "fontSize") ?? d.FontSize,
            TextGray = ReadDouble(root, "textGray") ?? d.TextGray,
            TextOpacity = ReadDouble(root, "textOpacity") ?? d.TextOpacity,
            ShowBox = ReadBool(root, "showBox") ?? d.ShowBox,
            ShowMenuBarIcon = ReadBool(root, "showMenuBarIcon") ?? d.ShowMenuBarIcon,
            HudOnLeft = ReadBool(root, "hudOnLeft") ?? d.HudOnLeft,
            CaptureRect = ReadCaptureRect(root),
            ApiKey = ReadString(root, "apiKey"),
            OpenAIApiKey = ReadString(root, "openaiApiKey"),
            GeminiApiKey = ReadString(root, "geminiApiKey"),
        };
        return config.Sanitized();
    }

    public static AppConfig Decode(string json) => Decode(System.Text.Encoding.UTF8.GetBytes(json));

    /// <summary>
    /// Clamps numbers into safe ranges, restores defaults for blank or unknown strings, and makes the model follow
    /// the provider.
    /// </summary>
    public AppConfig Sanitized()
    {
        var d = Default;
        // ToLowerInvariant: with a Turkish culture ToLower() would turn "HIGH" into "hıgh".
        var effort = Effort.Trim().ToLowerInvariant();
        var captureRect = CaptureRect;
        if (captureRect is not null
            && !(double.IsFinite(captureRect.X) && double.IsFinite(captureRect.Y)
                 && double.IsFinite(captureRect.Width) && double.IsFinite(captureRect.Height)
                 && captureRect.Width > 0 && captureRect.Height > 0))
        {
            captureRect = null;
        }

        return this with
        {
            Model = Provider.ResolvedModel(Model),
            Effort = effort.Length == 0 || AllowedEfforts.Contains(effort) ? effort : d.Effort,
            Prompt = Prompt.Trim().Length == 0 ? d.Prompt : Prompt,
            MaxTokens = Math.Clamp(MaxTokens, 1_024, 128_000),
            AutoHideSeconds = double.IsFinite(AutoHideSeconds) ? Math.Clamp(AutoHideSeconds, 0, 3_600) : d.AutoHideSeconds,
            MaxImageLongEdge = Math.Clamp(MaxImageLongEdge, 256, 8_000),
            JpegQuality = double.IsFinite(JpegQuality) ? Math.Clamp(JpegQuality, 0.3, 1) : d.JpegQuality,
            HudWidth = double.IsFinite(HudWidth) ? Math.Clamp(HudWidth, 240, 1_600) : d.HudWidth,
            FontSize = double.IsFinite(FontSize) ? Math.Clamp(FontSize, FontSizeMin, FontSizeMax) : d.FontSize,
            TextGray = double.IsFinite(TextGray) ? Math.Clamp(TextGray, 0, 1) : d.TextGray,
            // Below ~0.15 the answer would be practically invisible.
            TextOpacity = double.IsFinite(TextOpacity) ? Math.Clamp(TextOpacity, 0.15, 1) : d.TextOpacity,
            CaptureRect = captureRect,
        };
    }

    /// <summary>The settings as a JSON object with the file's key names; null fields are left out.</summary>
    public JsonObject ToJsonObject()
    {
        var obj = new JsonObject
        {
            ["provider"] = Provider.Id(),
            ["model"] = Model,
            ["effort"] = Effort,
            ["maxTokens"] = MaxTokens,
            ["prompt"] = Prompt,
            ["autoShow"] = AutoShow,
            ["autoHideSeconds"] = AutoHideSeconds,
            ["maxImageLongEdge"] = MaxImageLongEdge,
            ["jpegQuality"] = JpegQuality,
            ["hudWidth"] = HudWidth,
            ["fontSize"] = FontSize,
            ["textGray"] = TextGray,
            ["textOpacity"] = TextOpacity,
            ["showBox"] = ShowBox,
            ["showMenuBarIcon"] = ShowMenuBarIcon,
            ["hudOnLeft"] = HudOnLeft,
        };
        if (CaptureRect is { } rect) obj["captureRect"] = CaptureRectJson(rect);
        if (ApiKey is not null) obj["apiKey"] = ApiKey;
        if (OpenAIApiKey is not null) obj["openaiApiKey"] = OpenAIApiKey;
        if (GeminiApiKey is not null) obj["geminiApiKey"] = GeminiApiKey;
        return obj;
    }

    internal static JsonObject CaptureRectJson(CaptureRect rect) => new()
    {
        ["x"] = rect.X,
        ["y"] = rect.Y,
        ["width"] = rect.Width,
        ["height"] = rect.Height,
    };

    // Each reader returns null for a missing, null or wrongly typed value, like Swift's `try? decodeIfPresent`.

    private static bool TryGet(JsonElement obj, string name, out JsonElement value) =>
        obj.TryGetProperty(name, out value) && value.ValueKind != JsonValueKind.Null;

    private static string? ReadString(JsonElement obj, string name) =>
        TryGet(obj, name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static bool? ReadBool(JsonElement obj, string name) =>
        TryGet(obj, name, out var v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? v.GetBoolean()
            : null;

    private static double? ReadDouble(JsonElement obj, string name) =>
        TryGet(obj, name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var d) ? d : null;

    /// <summary>Whole numbers only (a fraction is a type mismatch, as in Swift); huge values saturate before clamping.</summary>
    private static int? ReadInt(JsonElement obj, string name)
    {
        if (!TryGet(obj, name, out var v) || v.ValueKind != JsonValueKind.Number) return null;
        if (v.TryGetInt64(out var l)) return (int)Math.Clamp(l, int.MinValue, int.MaxValue);
        return null;
    }

    private static CaptureRect? ReadCaptureRect(JsonElement root)
    {
        if (!TryGet(root, "captureRect", out var v) || v.ValueKind != JsonValueKind.Object) return null;
        var x = ReadDouble(v, "x");
        var y = ReadDouble(v, "y");
        var width = ReadDouble(v, "width");
        var height = ReadDouble(v, "height");
        if (x is null || y is null || width is null || height is null) return null;
        return new CaptureRect(x.Value, y.Value, width.Value, height.Value);
    }
}
