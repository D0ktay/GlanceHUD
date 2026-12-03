using System.Text.Json.Nodes;
using GlanceCore;

namespace GlanceCore.Tests;

public class AppConfigTests
{
    private static AppConfig Decode(string json) => AppConfig.Decode(json);

    [Fact]
    public void EmptyObjectGivesDefaults() => Assert.Equal(AppConfig.Default, Decode("{}"));

    [Fact]
    public void DefaultsMatchSpec()
    {
        var config = AppConfig.Default;
        Assert.Equal("claude-opus-5-5", config.Model);
        Assert.False(config.AutoShow);
        Assert.Equal(10, config.AutoHideSeconds);
        Assert.Equal(11, config.FontSize);
        Assert.Equal(0.5, config.TextGray);
        Assert.Equal(0.7, config.TextOpacity);
        Assert.False(config.ShowBox);
        Assert.Null(config.ApiKey);
    }

    [Fact]
    public void TextToneIsClampedSoItNeverVanishes()
    {
        var config = Decode("""{"textGray": 3, "textOpacity": 0}""");
        Assert.Equal(1, config.TextGray);
        Assert.Equal(0.15, config.TextOpacity);
        Assert.Equal(0.5, Decode("""{"textGray": 0.3, "textOpacity": 0.5}""").TextOpacity);
    }

    [Fact]
    public void BoxCanBeTurnedBackOn()
    {
        Assert.True(Decode("""{"showBox": true}""").ShowBox);
        Assert.False(Decode("""{"showBox": "yes"}""").ShowBox);
    }

    [Fact]
    public void AutoShowIsOptIn()
    {
        Assert.True(Decode("""{"autoShow": true}""").AutoShow);
        Assert.False(Decode("{}").AutoShow);
    }

    [Fact]
    public void PartialFileOverridesOnlyGivenFields()
    {
        var config = Decode("""{"model": "claude-sonnet-5-5", "autoHideSeconds": 0, "apiKey": "sk-test"}""");
        Assert.Equal("claude-sonnet-5-5", config.Model);
        Assert.Equal(0, config.AutoHideSeconds);
        Assert.Equal("sk-test", config.ApiKey);
        Assert.Equal(AppConfig.DefaultPrompt, config.Prompt);
        Assert.Equal(AppConfig.Default.MaxTokens, config.MaxTokens);
    }

    [Fact]
    public void MistypedFieldFallsBackToDefault()
    {
        var config = Decode("""{"maxTokens": "lots", "fontSize": 15}""");
        Assert.Equal(AppConfig.Default.MaxTokens, config.MaxTokens);
        Assert.Equal(15, config.FontSize);
    }

    [Fact]
    public void OutOfRangeValuesAreClamped()
    {
        var config = Decode("""{"maxTokens": 10, "autoHideSeconds": -5, "maxImageLongEdge": 100000, "jpegQuality": 7, "hudWidth": 50, "fontSize": 200}""");
        Assert.Equal(1_024, config.MaxTokens);
        Assert.Equal(0, config.AutoHideSeconds);
        Assert.Equal(8_000, config.MaxImageLongEdge);
        Assert.Equal(1, config.JpegQuality);
        Assert.Equal(240, config.HudWidth);
        Assert.Equal(32, config.FontSize);
    }

    [Fact]
    public void BlankAndUnknownStringsRestoreDefaults()
    {
        var config = Decode("""{"model": "  ", "prompt": "", "effort": "hight"}""");
        Assert.Equal(AppConfig.Default.Model, config.Model);
        Assert.Equal(AppConfig.DefaultPrompt, config.Prompt);
        Assert.Equal(AppConfig.Default.Effort, config.Effort);
    }

    [Fact]
    public void EffortIsNormalisedAndMayBeEmpty()
    {
        Assert.Equal("high", Decode("""{"effort": " HIGH "}""").Effort);
        Assert.Equal("", Decode("""{"effort": ""}""").Effort);
    }

    // Windows-specific additions.

    [Fact]
    public void EffortIsLowercasedTheSameUnderATurkishCulture()
    {
        var previous = Thread.CurrentThread.CurrentCulture;
        try
        {
            Thread.CurrentThread.CurrentCulture = new System.Globalization.CultureInfo("tr-TR");
            Assert.Equal("high", Decode("""{"effort": "HIGH"}""").Effort);
            Assert.Equal("xhigh", Decode("""{"effort": "XHIGH"}""").Effort);
        }
        finally
        {
            Thread.CurrentThread.CurrentCulture = previous;
        }
    }

    [Fact]
    public void AByteOrderMarkFromNotepadIsAccepted()
    {
        var bytes = new byte[] { 0xEF, 0xBB, 0xBF }.Concat(System.Text.Encoding.UTF8.GetBytes("""{"fontSize": 13}""")).ToArray();
        Assert.Equal(13, AppConfig.Decode(bytes).FontSize);
    }

    [Fact]
    public void ATopLevelValueOtherThanAnObjectIsRejected()
    {
        Assert.ThrowsAny<Exception>(() => Decode("[1, 2]"));
        Assert.ThrowsAny<Exception>(() => Decode("{not json"));
    }
}

public class ConfigStoreTests
{
    [Fact]
    public void MissingFileLoadsDefaultsWithoutWarning()
    {
        using var temp = new TempStore();
        var result = temp.Store.Load();
        Assert.Equal(AppConfig.Default, result.Config);
        Assert.Null(result.Warning);
    }

    [Fact]
    public void WritesDefaultsOnceWithPrivatePermissions()
    {
        using var temp = new TempStore();
        Assert.True(temp.Store.WriteDefaultIfMissing());
        Assert.Equal(AppConfig.Default, temp.Store.Load().Config);
        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(temp.Store.FilePath));
        }
        var text = temp.ReadRaw();
        Assert.DoesNotContain("apiKey", text);
        // Turkish letters stay readable, not ö-escaped.
        Assert.Contains("Bu ekran görüntüsüne bak", text);
        Assert.False(temp.Store.WriteDefaultIfMissing());
    }

    [Fact]
    public void DefaultFileIsPrettyPrintedWithSortedKeys()
    {
        using var temp = new TempStore();
        temp.Store.WriteDefaultIfMissing();
        var text = temp.ReadRaw();
        Assert.Contains("\n  \"autoHideSeconds\"", text.Replace("\r\n", "\n"));
        var keys = JsonNode.Parse(text)!.AsObject().Select(pair => pair.Key).ToList();
        Assert.Equal(keys.OrderBy(key => key, StringComparer.Ordinal).ToList(), keys);
        // Every setting except captureRect and the three optional API keys; provider included.
        Assert.Equal(16, keys.Count);
        Assert.Contains("provider", keys);
    }

    [Fact]
    public void NeverOverwritesAnExistingFile()
    {
        using var temp = new TempStore();
        temp.WriteRaw("""{"model": "mine"}""");
        Assert.False(temp.Store.WriteDefaultIfMissing());
        Assert.Equal("mine", temp.Store.Load().Config.Model);
    }

    [Fact]
    public void BrokenFileFallsBackWithWarning()
    {
        using var temp = new TempStore();
        temp.WriteRaw("{not json");
        var result = temp.Store.Load();
        Assert.Equal(AppConfig.Default, result.Config);
        Assert.Contains(temp.Store.FilePath, result.Warning);
    }

    [Fact]
    public void DefaultPathIsUnderTheRoamingAppData()
    {
        Assert.EndsWith(Path.Combine("GlanceHUD", "config.json"), ConfigStore.DefaultPath);
        Assert.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), ConfigStore.DefaultPath);
    }
}

public class ApiKeySourceTests
{
    private static AppConfig Config(string? apiKey) => AppConfig.Default with { ApiKey = apiKey };

    private static Func<string, string?> Env(params (string Key, string Value)[] pairs) =>
        name => pairs.FirstOrDefault(pair => pair.Key == name).Value;

    /// <summary>A credential store holding <paramref name="value"/> under the Claude target only.</summary>
    private static Func<string, string?> Store(string? value) => target => target == "GlanceHUD" ? value : null;

    [Fact]
    public void EnvironmentWinsOverCredentialManagerAndFile()
    {
        var key = ApiKeySource.Resolve(Provider.Claude, Env(("ANTHROPIC_API_KEY", " env-key\n")), Store("kc-key"),
            Config("file-key"));
        Assert.Equal("env-key", key);
    }

    [Fact]
    public void CredentialManagerWinsOverFile()
    {
        Assert.Equal("kc-key", ApiKeySource.Resolve(Provider.Claude, Env(), Store("kc-key"), Config("file-key")));
    }

    [Fact]
    public void BlankSourcesAreSkipped()
    {
        var key = ApiKeySource.Resolve(Provider.Claude, Env(("ANTHROPIC_API_KEY", "  ")), Store(""), Config("file-key"));
        Assert.Equal("file-key", key);
    }

    [Fact]
    public void NoKeyAnywhereGivesNull()
    {
        Assert.Null(ApiKeySource.Resolve(Provider.Claude, Env(), Store(null), Config(null)));
    }

    // Windows-specific: the bytes Credential Manager hands back.

    [Fact]
    public void CmdkeyStoresUtf16LittleEndian()
    {
        var blob = System.Text.Encoding.Unicode.GetBytes("sk-ant-api03-abc");
        Assert.Equal("sk-ant-api03-abc", ApiKeySource.DecodeCredentialBlob(blob));
    }

    [Fact]
    public void Utf8BlobsFromOtherToolsAreReadToo()
    {
        Assert.Equal("sk-ant-xyz", ApiKeySource.DecodeCredentialBlob(System.Text.Encoding.UTF8.GetBytes("sk-ant-xyz")));
        Assert.Equal("sk-ant-xy", ApiKeySource.DecodeCredentialBlob(System.Text.Encoding.UTF8.GetBytes("sk-ant-xy")));
    }

    [Fact]
    public void TrailingNulsAndEmptyBlobs()
    {
        Assert.Equal("key", ApiKeySource.DecodeCredentialBlob(System.Text.Encoding.Unicode.GetBytes("key\0")));
        Assert.Equal("", ApiKeySource.DecodeCredentialBlob([]));
    }
}

public class FontSizeStepTests
{
    [Fact]
    public void ResetSizeIsNinePoints() => Assert.Equal(9, AppConfig.BaseFontSize);

    [Fact]
    public void StepsByHalfAPoint()
    {
        Assert.Equal(0.5, AppConfig.FontSizeStep);
        Assert.Equal(9.5, AppConfig.SteppedFontSize(9, 1));
        Assert.Equal(8.5, AppConfig.SteppedFontSize(9, -1));
    }

    [Fact]
    public void SnapsOddSizesToTheHalfPointGrid()
    {
        Assert.Equal(9.5, AppConfig.SteppedFontSize(9.3, 1));
        Assert.Equal(9, AppConfig.SteppedFontSize(9.3, -1));
    }

    [Fact]
    public void StaysInsideTheAllowedRange()
    {
        Assert.Equal(6, AppConfig.FontSizeMin);
        Assert.Equal(32, AppConfig.FontSizeMax);
        Assert.Equal(6, AppConfig.SteppedFontSize(6, -1));
        Assert.Equal(32, AppConfig.SteppedFontSize(32, 1));
    }

    [Fact]
    public void SmallSizesSurviveLoading()
    {
        Assert.Equal(7.5, AppConfig.Decode("""{"fontSize": 7.5}""").FontSize);
        Assert.Equal(6, AppConfig.Decode("""{"fontSize": 2}""").FontSize);
    }

    [Fact]
    public void WritingFontSizeKeepsEveryOtherKey()
    {
        using var temp = new TempStore();
        temp.WriteRaw("""{"model": "mine", "fontSize": 9, "unknownKey": 1, "apiKey": "secret"}""");
        temp.Store.WriteFontSize(9.5);
        var obj = JsonNode.Parse(temp.ReadRaw())!.AsObject();
        Assert.Equal(9.5, obj["fontSize"]!.GetValue<double>());
        Assert.Equal("mine", obj["model"]!.GetValue<string>());
        Assert.Equal(1, obj["unknownKey"]!.GetValue<int>());
        Assert.Equal("secret", obj["apiKey"]!.GetValue<string>());
        Assert.Equal(9.5, temp.Store.Load().Config.FontSize);
    }

    [Fact]
    public void WritingFontSizeLeavesABrokenFileAlone()
    {
        using var temp = new TempStore();
        temp.WriteRaw("{not json");
        Assert.ThrowsAny<Exception>(() => temp.Store.WriteFontSize(10));
        Assert.Equal("{not json", temp.ReadRaw());
    }

    [Fact]
    public void RewritingKeepsTurkishTextReadable()
    {
        using var temp = new TempStore();
        temp.WriteRaw("""{"prompt": "Ekrandaki soruyu çöz, kısa yanıt ver."}""");
        temp.Store.WriteFontSize(10);
        Assert.Contains("Ekrandaki soruyu çöz, kısa yanıt ver.", temp.ReadRaw());
    }
}
