import Foundation
import Security

/// Finds the active provider's API key: environment first (handy for terminal runs), then the Keychain, then the
/// config file. Each provider has its own variables, Keychain account and config field, so a key is never sent
/// to another company.
public enum APIKeySource {
    public static let keychainService = "GlanceHUD"

    /// `keychain` reads the generic password for the given account under `keychainService`.
    public static func resolve(
        for provider: Provider,
        environment: [String: String],
        keychain: (_ account: String) -> String?,
        config: AppConfig
    ) -> String? {
        for variable in provider.environmentVariables {
            if let key = environment[variable]?.trimmed, !key.isEmpty { return key }
        }
        if let key = keychain(provider.keychainAccount)?.trimmed, !key.isEmpty { return key }
        if let key = provider.configKey(in: config)?.trimmed, !key.isEmpty { return key }
        return nil
    }

    /// Generic-password item added with
    /// `security add-generic-password -s GlanceHUD -a <account> -w` (account: `anthropic-api-key`,
    /// `openai-api-key` or `gemini-api-key`).
    public static func readKeychain(account: String) -> String? {
        let query: [String: Any] = [
            kSecClass as String: kSecClassGenericPassword,
            kSecAttrService as String: keychainService,
            kSecAttrAccount as String: account,
            kSecReturnData as String: true,
            kSecMatchLimit as String: kSecMatchLimitOne,
        ]
        var item: CFTypeRef?
        guard SecItemCopyMatching(query as CFDictionary, &item) == errSecSuccess,
              let data = item as? Data
        else { return nil }
        return String(data: data, encoding: .utf8)
    }
}
