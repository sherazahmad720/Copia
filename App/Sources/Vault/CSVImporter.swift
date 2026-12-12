import Foundation

/// Imports password CSVs exported by Chrome, Safari/Passwords, Firefox, Bitwarden, 1Password, LastPass, Edge.
enum CSVImporter {
    static func parse(_ text: String) -> [[String]] {
        var rows: [[String]] = []
        var row: [String] = []
        var field = ""
        var inQuotes = false
        var chars = Array(text.replacingOccurrences(of: "\r\n", with: "\n"))
        if chars.first == "\u{FEFF}" { chars.removeFirst() }
        var i = 0
        while i < chars.count {
            let c = chars[i]
            if inQuotes {
                if c == "\"" {
                    if i + 1 < chars.count, chars[i + 1] == "\"" { field.append("\""); i += 1 } else { inQuotes = false }
                } else {
                    field.append(c)
                }
            } else {
                switch c {
                case "\"": inQuotes = true
                case ",": row.append(field); field = ""
                case "\n", "\r": row.append(field); field = ""; rows.append(row); row = []
                default: field.append(c)
                }
            }
            i += 1
        }
        if !field.isEmpty || !row.isEmpty { row.append(field); rows.append(row) }
        return rows.filter { !($0.count == 1 && $0[0].isEmpty) }
    }

    static func importLogins(from text: String) -> [VaultItem] {
        let rows = parse(text)
        guard let header = rows.first?.map({ $0.lowercased().trimmingCharacters(in: .whitespaces) }) else { return [] }
        func col(_ names: [String]) -> Int? { names.lazy.compactMap { header.firstIndex(of: $0) }.first }
        let title = col(["name", "title", "account"])
        let url = col(["url", "login_uri", "website", "web site", "login url"])
        let user = col(["username", "login_username", "user name", "login", "email"])
        let pass = col(["password", "login_password"])
        let note = col(["note", "notes", "extra", "comments"])
        let totp = col(["totp", "login_totp", "otpauth", "one-time password", "otp"])
        guard pass != nil || note != nil else { return [] }

        return rows.dropFirst().compactMap { r -> VaultItem? in
            func v(_ i: Int?) -> String { i.flatMap { $0 < r.count ? r[$0] : nil }?.trimmingCharacters(in: .whitespaces) ?? "" }
            let password = v(pass), username = v(user), site = v(url)
            if password.isEmpty && username.isEmpty && v(note).isEmpty { return nil }
            var name = v(title)
            if name.isEmpty { name = DomainMatcher.host(of: site) ?? "Imported login" }
            var item = VaultItem(kind: password.isEmpty && username.isEmpty ? .note : .login, title: name)
            item.username = username
            item.password = password
            if !site.isEmpty { item.urls = [site] }
            item.notes = v(note)
            item.totpSecret = v(totp)
            item.tags = ["imported"]
            return item
        }
    }
}
