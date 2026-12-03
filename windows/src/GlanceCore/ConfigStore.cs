using System.Text.Json.Nodes;

namespace GlanceCore;

/// <summary>Reads and seeds <c>%APPDATA%\GlanceHUD\config.json</c> (or any path given, for tests).</summary>
public sealed class ConfigStore
{
    public sealed record LoadResult(AppConfig Config, string? Warning);

    public string FilePath { get; }

    public ConfigStore(string filePath)
    {
        FilePath = filePath;
    }

    /// <summary><c>%APPDATA%\GlanceHUD\config.json</c> — the roaming profile, next to other per-user settings.</summary>
    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "GlanceHUD", "config.json");

    /// <summary>The defaults when the file is missing; the defaults plus a warning when it cannot be used.</summary>
    public LoadResult Load()
    {
        if (!File.Exists(FilePath)) return new LoadResult(AppConfig.Default, null);
        try
        {
            return new LoadResult(AppConfig.Decode(File.ReadAllBytes(FilePath)), null);
        }
        catch (Exception)
        {
            return new LoadResult(AppConfig.Default, UIText.ConfigUnreadable(FilePath));
        }
    }

    /// <summary>Writes the default settings so the user has a file to edit. Never overwrites an existing file.</summary>
    public bool WriteDefaultIfMissing()
    {
        if (File.Exists(FilePath)) return false;
        WriteAtomically(JsonText.SerializeSorted(AppConfig.Default.ToJsonObject()));
        return true;
    }

    /// <summary>
    /// Writes only the capture region, leaving every other key in the file (even unknown ones) untouched.
    /// null removes it, so capture returns to the whole screen.
    /// </summary>
    public void WriteCaptureRect(CaptureRect? rect) => UpdateKeys(obj =>
    {
        if (rect is not null) obj["captureRect"] = AppConfig.CaptureRectJson(rect);
        else obj.Remove("captureRect");
    });

    /// <summary>Writes only the font size, leaving every other key in the file untouched.</summary>
    public void WriteFontSize(double size) => UpdateKeys(obj => obj["fontSize"] = size);

    /// <summary>Writes only which corner the text sits in, leaving every other key untouched.</summary>
    public void WriteHudOnLeft(bool onLeft) => UpdateKeys(obj => obj["hudOnLeft"] = onLeft);

    /// <summary>Writes only which provider answers, leaving every other key untouched (creates the file if missing).</summary>
    public void WriteProvider(Provider provider) => UpdateKeys(obj => obj["provider"] = provider.Id());

    private void UpdateKeys(Action<JsonObject> change)
    {
        WriteDefaultIfMissing();
        // Never start from an empty object on a parse failure: that would wipe every other key
        // (a file-stored apiKey included). Throw and leave the file as it is.
        var existing = File.ReadAllBytes(FilePath);
        var node = JsonNode.Parse(JsonText.WithoutBom(existing).ToArray());
        if (node is not JsonObject obj)
            throw new InvalidDataException($"{FilePath} does not contain a JSON object.");
        change(obj);
        WriteAtomically(JsonText.SerializeSorted(obj));
    }

    /// <summary>Writes to a temporary file next to the target, then swaps it in, so a crash never leaves half a file.</summary>
    private void WriteAtomically(byte[] data)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(FilePath))!;
        Directory.CreateDirectory(directory);
        var temporary = Path.Combine(directory, $".{Path.GetFileName(FilePath)}.{Guid.NewGuid():N}.tmp");
        try
        {
            File.WriteAllBytes(temporary, data);
            RestrictToOwner(temporary);
            File.Move(temporary, FilePath, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }

    /// <summary>
    /// The file may later hold an API key. On Unix (where the tests also run) that means mode 0600; on Windows
    /// %APPDATA% is already readable only by the user, so nothing is changed.
    /// </summary>
    private static void RestrictToOwner(string path)
    {
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
    }
}
