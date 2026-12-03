import Foundation

public enum GlanceError: Error, Equatable, Sendable {
    case missingAPIKey
    case screenPermissionDenied
    case captureFailed(String)
    case http(status: Int, type: String?, message: String?)
    case network(code: Int, description: String)
    case stream(type: String, message: String)

    /// Error `type` given to a Gemini 400 whose details say the key itself is invalid.
    public static let invalidKeyType = "API_KEY_INVALID"

    /// Parses an API error body. All three providers wrap the error in `{"error": {...}}`:
    /// - Claude: `{"type":"error","error":{"type":"authentication_error","message":"..."}}`
    /// - OpenAI: `{"error":{"message":"...","type":"invalid_request_error","param":null,"code":"..."}}`
    /// - Gemini: `{"error":{"code":400,"message":"...","status":"INVALID_ARGUMENT","details":[{"reason":"API_KEY_INVALID",...}]}}`
    /// The type is `type`, else Gemini's `status`, else OpenAI's `code`. As before, a `type` or `message` of the
    /// wrong JSON type makes both unreadable.
    public static func fromHTTP(status: Int, body: Data) -> GlanceError {
        guard let root = (try? JSONSerialization.jsonObject(with: body)) as? [String: Any],
              let inner = root["error"] as? [String: Any],
              case .valid(let type) = StrictString(inner["type"]),
              case .valid(let message) = StrictString(inner["message"])
        else { return .http(status: status, type: nil, message: nil) }

        let invalidKey = inner.objects("details").contains { $0.string("reason") == invalidKeyType }
        let resolvedType = invalidKey ? invalidKeyType : type ?? inner.string("status") ?? inner.string("code")
        return .http(status: status, type: resolvedType, message: message)
    }

    /// An optional string field read the way `Decodable` would: absent or null is a valid nil, any other
    /// non-string value is invalid.
    private enum StrictString {
        case valid(String?)
        case invalid

        init(_ value: Any?) {
            switch value {
            case nil, is NSNull: self = .valid(nil)
            case let string as String: self = .valid(string)
            default: self = .invalid
            }
        }
    }

    /// Normalises transport errors; cancellations become `CancellationError` so callers can ignore them.
    public static func wrap(_ error: any Error) -> any Error {
        if error is CancellationError || error is GlanceError { return error }
        if let urlError = error as? URLError {
            if urlError.code == .cancelled { return CancellationError() }
            return GlanceError.network(code: urlError.code.rawValue, description: urlError.localizedDescription)
        }
        return GlanceError.network(code: 0, description: error.localizedDescription)
    }

    /// The Turkish message for the HUD; `provider` is the one that was asked, named where the text names a service.
    public func userMessage(for provider: Provider) -> String {
        switch self {
        case .missingAPIKey:
            return UIText.missingAPIKey(provider)
        case .screenPermissionDenied:
            return UIText.screenPermissionDenied
        case .captureFailed(let detail):
            return "Ekran yakalanamadı: \(detail)"
        case .http(let status, let type, let message):
            return Self.httpMessage(status: status, type: type, message: message, provider: provider)
        case .network(let code, let description):
            switch URLError.Code(rawValue: code) {
            case .notConnectedToInternet, .networkConnectionLost:
                return "İnternet bağlantısı yok ya da koptu."
            case .timedOut:
                return "İstek zaman aşımına uğradı. Yeniden deneyin."
            default:
                return "Bağlantı hatası: \(description)"
            }
        case .stream(let type, let message):
            // Claude's overload error, and Gemini's status for the same thing.
            if type == "overloaded_error" || type == "UNAVAILABLE" { return UIText.busy(provider) }
            return "Yanıt sırasında hata (\(type)): \(message)"
        }
    }

    private static func httpMessage(status: Int, type: String?, message: String?, provider: Provider) -> String {
        let name = provider.displayName
        let summary: String
        switch status {
        // Gemini reports a bad key as 400 INVALID_ARGUMENT with the reason in the details.
        case _ where status == 401 || type == invalidKeyType:
            summary = "\(name) API anahtarı geçersiz (\(status)). Anahtarı kontrol edin."
        case 400: summary = "İstek kabul edilmedi (400)."
        case 402: summary = "Hesapta ödeme sorunu var (402)."
        case 403: summary = "Bu anahtarın bu işleme izni yok (403)."
        case 404: summary = "Model bulunamadı (404). Ayar dosyasındaki \"model\" adını kontrol edin."
        case 413: summary = "İstek çok büyük (413). Ayar dosyasında \"maxImageLongEdge\" değerini düşürün."
        case 429: summary = "İstek sınırına takıldınız (429). Biraz bekleyip yeniden deneyin."
        // 529 is Claude's "overloaded"; Gemini uses 503 UNAVAILABLE.
        case _ where status == 529 || (status == 503 && type == "UNAVAILABLE"):
            summary = "\(name) şu an çok yoğun (\(status)). Biraz sonra yeniden deneyin."
        case 500...599: summary = "Sunucu hatası (\(status)). Biraz sonra yeniden deneyin."
        default: summary = "API hatası (\(status))."
        }
        guard let message, !message.isEmpty else { return summary }
        let detail = message.count > 240 ? String(message.prefix(240)) + "…" : message
        return "\(summary)\n\(type.map { "\($0): " } ?? "")\(detail)"
    }
}
