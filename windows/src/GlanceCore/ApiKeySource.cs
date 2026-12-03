using System.Text;

namespace GlanceCore;

/// <summary>
/// Finds the Anthropic API key: environment first (handy for terminal runs), then Windows Credential Manager,
/// then the config file. The Credential Manager read itself lives in the app (it is a Win32 call); Core only
/// orders the sources and decodes the stored bytes.
/// </summary>
public static class ApiKeySource
{
    public const string EnvironmentVariable = "ANTHROPIC_API_KEY";
    /// <summary>Generic credential target name, as in <c>cmdkey /generic:GlanceHUD</c>.</summary>
    public const string CredentialTarget = "GlanceHUD";
    /// <summary>The user name the README suggests; only informative, the lookup is by target name.</summary>
    public const string CredentialUser = "anthropic-api-key";

    public static string? Resolve(Func<string, string?> environment, Func<string?> credentialStore, AppConfig config)
    {
        if (Trimmed(environment(EnvironmentVariable)) is { Length: > 0 } fromEnvironment) return fromEnvironment;
        if (Trimmed(credentialStore()) is { Length: > 0 } fromStore) return fromStore;
        if (Trimmed(config.ApiKey) is { Length: > 0 } fromFile) return fromFile;
        return null;
    }

    private static string? Trimmed(string? value) => value?.Trim();

    /// <summary>
    /// Decodes a credential blob. <c>cmdkey /pass</c> and the Credential Manager UI store the secret as
    /// UTF-16LE; some other tools store UTF-8. An API key is ASCII, so a blob whose every second byte is zero is
    /// UTF-16LE; anything else is read as UTF-8. Trailing NUL characters are dropped.
    /// </summary>
    public static string DecodeCredentialBlob(ReadOnlySpan<byte> blob)
    {
        if (blob.IsEmpty) return "";
        var looksUtf16 = blob.Length % 2 == 0;
        for (var i = 1; looksUtf16 && i < blob.Length; i += 2)
        {
            if (blob[i] != 0) looksUtf16 = false;
        }
        var text = looksUtf16 ? Encoding.Unicode.GetString(blob) : Encoding.UTF8.GetString(blob);
        return text.TrimEnd('\0');
    }
}
