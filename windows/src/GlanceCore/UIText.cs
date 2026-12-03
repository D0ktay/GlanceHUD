namespace GlanceCore;

/// <summary>Every user-facing string, in Turkish. Same wording as the macOS app, with Windows key names.</summary>
public static class UIText
{
    private static readonly string Trigger = HotKeySpec.Trigger.Label;
    private static readonly string Toggle = HotKeySpec.Toggle.Label;

    public static readonly string NoResponseYet = $"Henüz yanıt yok.\n{Trigger} ile ekranı yakalayıp sorun.";
    /// <summary>Shown only if the user calls up the HUD before the answer has started.</summary>
    public const string Waiting = "…";
    public const string EmptyAnswer = "(Boş yanıt geldi.)";
    public const string TruncatedNote = "… (yanıt uzunluk sınırında kesildi)";
    public const string Incomplete = "Bağlantı, yanıt bitmeden kesildi. Yeniden deneyin.";

    public static readonly string FooterIdle = $"{Trigger} sor · {Toggle} göster/gizle";
    public static readonly string FooterFailed = $"Hata · {Trigger} ile yeniden deneyin";
    public static readonly string FooterNotice = $"GlanceHUD · {Toggle} gizle";
    public static string FooterWaiting(string model) => $"{model} · bekleniyor";
    public static string FooterStreaming(string model) => $"{model} · yazıyor…";
    public static string FooterDone(string model) => $"{model} · {Toggle} gizle/göster";

    public static readonly string Ready = $"GlanceHUD hazır.\n{Trigger}: ekranı yakala ve sor\n{Toggle}: göster / gizle";
    public static readonly string MenuTrigger = $"Ekranı yakala ve sor   {Trigger}";
    public static readonly string MenuToggle = $"HUD'u göster / gizle   {Toggle}";
    public const string MenuCalibrate = "Yakalama bölgesini seç…";
    public const string MenuFullScreen = "Tüm ekranı yakala";
    public const string MenuOpenConfig = "Ayar dosyasını aç";
    public const string MenuQuit = "GlanceHUD'dan çık";

    public const string CalibrationHint = "Yakalanacak bölgeyi sürükleyerek seçin   ·   Esc: iptal";

    public static readonly string RegionSaved = $"Yakalama bölgesi kaydedildi. Bir sonraki {Trigger} yalnızca bu bölgeyi gönderir.";
    public const string RegionCleared = "Artık ekranın tamamı yakalanıyor.";
    public const string RegionFailed = "Bölge kaydedilemedi.";

    /// <summary>
    /// Windows counterpart of the Keychain instructions: a generic credential in Credential Manager, under the
    /// active provider's target. <c>cmdkey ... /pass</c> without a value asks for the key, so it never lands in
    /// the shell history.
    /// </summary>
    public static string MissingApiKey(Provider provider) =>
        $"{provider.DisplayName()} API anahtarı bulunamadı. Kimlik Bilgileri Yöneticisi'ne eklemek için Komut İstemi'nde:\n" +
        $"{CmdkeyCommand(provider)}\n" +
        $"(ya da ayar dosyasına \"{provider.ConfigKeyField()}\" alanını yazın)";

    /// <summary>The command that stores <paramref name="provider"/>'s key; the installer prints the same one.</summary>
    public static string CmdkeyCommand(Provider provider) =>
        $"cmdkey /generic:{provider.CredentialTarget()} /user:{provider.CredentialUser()} /pass";

    public static string Busy(Provider provider) =>
        $"{provider.DisplayName()} şu an çok yoğun. Biraz sonra yeniden deneyin.";

    public static string Refused(string? category, Provider provider)
    {
        var detail = category is null ? "" : $" (kategori: {category})";
        return $"{provider.DisplayName()} bu isteği yanıtlamadı; güvenlik denetimi takıldı{detail}. Farklı bir ekranla ya da istemle deneyin.";
    }

    public const string ConfigWarningShort = "Ayar dosyası hatalı";

    public static string ConfigUnreadable(string path) =>
        $"Ayar dosyası okunamadı, varsayılanlar kullanılıyor:\n{path}";

    /// <summary><paramref name="status"/> is the Win32 error code from RegisterHotKey (e.g. 1409, already registered).</summary>
    public static string HotKeyFailed(string label, int status) =>
        $"{label} kısayolu kaydedilemedi (hata {status}). Başka bir uygulama kullanıyor olabilir.";

    public static string CaptureFailed(string detail) => $"Ekran yakalanamadı: {detail}";

    public static string CaptureTimedOut(int seconds) => $"{seconds} saniye içinde tamamlanmadı";
}
