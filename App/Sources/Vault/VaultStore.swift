import AppKit
import CryptoKit
import Observation

@MainActor
@Observable
final class VaultStore {
    enum State: Equatable { case missing, locked, unlocked }

    private(set) var state: State = .missing
    private(set) var items: [VaultItem] = []
    private(set) var isWorking = false
    private(set) var revision = 0
    /// Touch ID is only offered after one master-password unlock per app launch (when required by settings).
    private(set) var passwordUnlockedThisSession = false

    @ObservationIgnored private var key: SymmetricKey?
    @ObservationIgnored private var file: VaultFile?
    @ObservationIgnored private var lastActivity = Date()
    @ObservationIgnored private var timer: Timer?
    @ObservationIgnored private var observers: [NSObjectProtocol] = []
    @ObservationIgnored private let settings: SettingsStore
    @ObservationIgnored var onLockChange: ((Bool) -> Void)?

    nonisolated private static let payloadAAD = Data("copia-vault-payload-v1".utf8)
    nonisolated private static let wrapAAD = Data("copia-vault-key-v1".utf8)

    init(settings: SettingsStore) {
        self.settings = settings
        loadFile()
        timer = Timer.scheduledTimer(withTimeInterval: 20, repeats: true) { [weak self] _ in
            Task { @MainActor in self?.checkAutoLock() }
        }
        let ws = NSWorkspace.shared.notificationCenter
        // Real lock events only: the Mac sleeping or switching user. (Not the display turning off — that happens
        // constantly while idle and made the vault ask for Touch ID again and again.)
        for name in [NSWorkspace.willSleepNotification, NSWorkspace.sessionDidResignActiveNotification] {
            observers.append(ws.addObserver(forName: name, object: nil, queue: .main) { [weak self] _ in
                MainActor.assumeIsolated {
                    if self?.settings.value.lockOnSleep == true && self?.settings.value.keepVaultUnlocked == false { self?.lock() }
                }
            })
        }
        observers.append(DistributedNotificationCenter.default().addObserver(forName: .init("com.apple.screenIsLocked"), object: nil, queue: .main) { [weak self] _ in
            MainActor.assumeIsolated {
                if self?.settings.value.lockOnSleep == true && self?.settings.value.keepVaultUnlocked == false { self?.lock() }
            }
        })
    }

    private func loadFile() {
        if let f = try? JSONIO.read(VaultFile.self, from: AppPaths.vaultFile) {
            file = f
            state = .locked
        } else {
            file = nil
            state = .missing
        }
    }

    var isUnlocked: Bool { state == .unlocked }

    /// "Keep vault unlocked": open silently from the keychain at launch, never auto-lock.
    func autoUnlockIfKept() {
        guard settings.value.keepVaultUnlocked, state == .locked, let data = BiometricKeyStore.retrieveSilently() else { return }
        if (try? open(with: SymmetricKey(data: data))) != nil {
            passwordUnlockedThisSession = true
            setUnlocked()
        }
    }

    /// Stores the key so Quick Unlock / Keep-unlocked work. Needs an unlocked vault.
    func storeKeyForQuickAccess() -> Bool {
        guard let key else { return false }
        return BiometricKeyStore.store(VaultCrypto.keyData(key))
    }

    var canUseBiometrics: Bool {
        settings.value.touchIDEnabled && BiometricKeyStore.hasStoredKey
            && (!settings.value.requirePasswordOnLaunch || passwordUnlockedThisSession)
    }

    func touch() { lastActivity = Date() }

    // MARK: Create / unlock / lock

    func create(password: String) async throws {
        isWorking = true
        defer { isWorking = false }
        let salt = VaultCrypto.randomBytes(16)
        let iterations = VaultCrypto.defaultIterations
        let kek = try await Task.detached { try VaultCrypto.deriveKey(password: password, salt: salt, iterations: iterations) }.value
        let vk = SymmetricKey(size: .bits256)
        let wrapped = try VaultCrypto.seal(VaultCrypto.keyData(vk), key: kek, aad: Self.wrapAAD)
        file = VaultFile(kdf: .init(iterations: iterations, salt: salt.base64EncodedString()),
                         wrappedKey: wrapped.base64EncodedString(), payload: "", updatedAt: Date())
        key = vk
        items = []
        try persist()
        passwordUnlockedThisSession = true
        setUnlocked()
    }

    func unlock(password: String) async throws {
        guard let file else { throw VaultCrypto.Failure.corrupt }
        isWorking = true
        defer { isWorking = false }
        let vk = try await Self.unwrapKey(file: file, password: password)
        try open(with: vk)
        passwordUnlockedThisSession = true
        if settings.value.touchIDEnabled || settings.value.keepVaultUnlocked { _ = BiometricKeyStore.store(VaultCrypto.keyData(vk)) }
        setUnlocked()
    }

    func unlockWithBiometrics() async -> Bool {
        guard canUseBiometrics else { return false }
        guard let data = await BiometricKeyStore.retrieve(reason: "unlock your Copia vault") else { return false }
        do {
            try open(with: SymmetricKey(data: data))
            setUnlocked()
            return true
        } catch {
            return false
        }
    }

    private nonisolated static func unwrapKey(file: VaultFile, password: String) async throws -> SymmetricKey {
        guard let salt = Data(base64Encoded: file.kdf.salt), let wrapped = Data(base64Encoded: file.wrappedKey) else {
            throw VaultCrypto.Failure.corrupt
        }
        let iterations = file.kdf.iterations
        return try await Task.detached {
            let kek = try VaultCrypto.deriveKey(password: password, salt: salt, iterations: iterations)
            guard let raw = try? VaultCrypto.open(wrapped, key: kek, aad: wrapAAD) else { throw VaultCrypto.Failure.wrongPassword }
            return SymmetricKey(data: raw)
        }.value
    }

    private func open(with vk: SymmetricKey) throws {
        guard let file else { throw VaultCrypto.Failure.corrupt }
        if file.payload.isEmpty {
            items = []
        } else {
            guard let blob = Data(base64Encoded: file.payload) else { throw VaultCrypto.Failure.corrupt }
            guard let plain = try? VaultCrypto.open(blob, key: vk, aad: Self.payloadAAD) else { throw VaultCrypto.Failure.wrongPassword }
            items = try JSONIO.decoder.decode([VaultItem].self, from: plain)
        }
        key = vk
    }

    private func setUnlocked() {
        state = .unlocked
        touch()
        revision &+= 1
        onLockChange?(false)
    }

    func lock() {
        guard state == .unlocked else { return }
        key = nil
        items = []
        state = .locked
        revision &+= 1
        onLockChange?(true)
    }

    /// Verifies the master password without changing state (for sensitive actions like plain export).
    func verify(password: String) async -> Bool {
        guard let file else { return false }
        return (try? await Self.unwrapKey(file: file, password: password)) != nil
    }

    func changePassword(current: String, new: String) async throws {
        guard let file, let key else { throw VaultCrypto.Failure.corrupt }
        isWorking = true
        defer { isWorking = false }
        _ = try await Self.unwrapKey(file: file, password: current)
        let salt = VaultCrypto.randomBytes(16)
        let iterations = VaultCrypto.defaultIterations
        let kek = try await Task.detached { try VaultCrypto.deriveKey(password: new, salt: salt, iterations: iterations) }.value
        let wrapped = try VaultCrypto.seal(VaultCrypto.keyData(key), key: kek, aad: Self.wrapAAD)
        var f = file
        f.kdf = .init(iterations: iterations, salt: salt.base64EncodedString())
        f.wrappedKey = wrapped.base64EncodedString()
        self.file = f
        try persist()
    }

    // MARK: Touch ID

    func setTouchID(_ on: Bool) -> Bool {
        if on {
            guard let key, BiometricKeyStore.isAvailable else { return false }
            return BiometricKeyStore.store(VaultCrypto.keyData(key))
        } else {
            BiometricKeyStore.delete()
            return true
        }
    }

    // MARK: Persistence

    private func persist() throws {
        guard var f = file, let key else { return }
        let json = try JSONIO.encoder().encode(items)
        f.payload = try VaultCrypto.seal(json, key: key, aad: Self.payloadAAD).base64EncodedString()
        f.updatedAt = Date()
        file = f
        try JSONIO.write(f, to: AppPaths.vaultFile, pretty: true)
    }

    private func commit() {
        revision &+= 1
        touch()
        do { try persist() } catch {
            Toast.shared.show("Could not save vault: \(error.localizedDescription)", icon: "exclamationmark.triangle.fill", duration: 3)
        }
    }

    var currentFile: VaultFile? { file }

    // MARK: Items

    func upsert(_ item: VaultItem) {
        guard isUnlocked else { return }
        var i = item
        i.updatedAt = Date()
        if let idx = items.firstIndex(where: { $0.id == i.id }) {
            let old = items[idx]
            if old.password != i.password, !old.password.isEmpty {
                i.passwordHistory.insert(PasswordHistoryEntry(password: old.password, changedAt: Date()), at: 0)
                i.passwordHistory = Array(i.passwordHistory.prefix(10))
                i.passwordChangedAt = Date()
            }
            items[idx] = i
        } else {
            if !i.password.isEmpty { i.passwordChangedAt = Date() }
            items.insert(i, at: 0)
        }
        commit()
    }

    func delete(_ id: UUID) {
        guard isUnlocked else { return }
        items.removeAll { $0.id == id }
        commit()
    }

    func toggleFavorite(_ id: UUID) {
        guard let idx = items.firstIndex(where: { $0.id == id }) else { return }
        items[idx].favorite.toggle()
        commit()
    }

    func markUsed(_ id: UUID) {
        guard let idx = items.firstIndex(where: { $0.id == id }) else { return }
        items[idx].lastUsedAt = Date()
        commit()
    }

    func item(_ id: UUID) -> VaultItem? { items.first { $0.id == id } }

    // MARK: Tags

    /// All tags with how many items use each, most used first.
    var tagCounts: [(tag: String, count: Int)] {
        var counts: [String: Int] = [:]
        for item in items { for t in Set(item.tags) { counts[t, default: 0] += 1 } }
        return counts.map { ($0.key, $0.value) }
            .sorted { $0.1 != $1.1 ? $0.1 > $1.1 : $0.0.localizedCaseInsensitiveCompare($1.0) == .orderedAscending }
    }

    static func normalizeTag(_ t: String) -> String {
        t.trimmingCharacters(in: CharacterSet(charactersIn: "# ,").union(.whitespacesAndNewlines)).lowercased()
    }

    func addTag(_ tag: String, to ids: [UUID]) {
        let t = Self.normalizeTag(tag)
        guard !t.isEmpty else { return }
        var changed = false
        for id in ids {
            if let i = items.firstIndex(where: { $0.id == id }), !items[i].tags.contains(t) {
                items[i].tags.append(t); changed = true
            }
        }
        if changed { commit() }
    }

    func removeTag(_ tag: String, from ids: [UUID]) {
        var changed = false
        for id in ids {
            if let i = items.firstIndex(where: { $0.id == id }), items[i].tags.contains(tag) {
                items[i].tags.removeAll { $0 == tag }; changed = true
            }
        }
        if changed { commit() }
    }

    func renameTag(_ old: String, to new: String) {
        let n = Self.normalizeTag(new)
        guard !n.isEmpty, n != old else { return }
        for i in items.indices where items[i].tags.contains(old) {
            items[i].tags = Array(NSOrderedSet(array: items[i].tags.map { $0 == old ? n : $0 })) as? [String] ?? items[i].tags
        }
        commit()
    }

    func deleteTag(_ tag: String) {
        for i in items.indices { items[i].tags.removeAll { $0 == tag } }
        commit()
    }

    /// Logins for this exact site (same host, or saved for the whole domain), best match first.
    func logins(for pageURL: String) -> [VaultItem] { scoredLogins(pageURL) { DomainMatcher.isSameSite($0) } }

    /// Logins saved for *other* subdomains of the same domain — shown only on request.
    func otherSiteLogins(for pageURL: String) -> [VaultItem] { scoredLogins(pageURL) { $0 == 1 } }

    private func scoredLogins(_ pageURL: String, keep: (Int) -> Bool) -> [VaultItem] {
        var scored: [(item: VaultItem, score: Int)] = []
        for item in items where item.kind == .login {
            let best = item.urls.map { DomainMatcher.matchScore(itemURL: $0, pageURL: pageURL) }.max() ?? 0
            if best > 0 && keep(best) { scored.append((item, best)) }
        }
        scored.sort { a, b in
            if a.score != b.score { return a.score > b.score }
            return (a.item.lastUsedAt ?? .distantPast) > (b.item.lastUsedAt ?? .distantPast)
        }
        return scored.map(\.item)
    }

    /// 2FA items for a web page: by saved website first, then by issuer name
    /// (e.g. an imported "Google" code matches accounts.google.com).
    func codes(for pageURL: String) -> [VaultItem] {
        guard let host = DomainMatcher.host(of: pageURL) else { return [] }
        let site = DomainMatcher.registrableDomain(host)
        let siteName = String(site.split(separator: ".").first ?? "").lowercased()
        let letters: (String) -> String = { $0.lowercased().filter { $0.isLetter || $0.isNumber } }
        var scored: [(item: VaultItem, score: Int)] = []
        for item in items where item.hasTOTP {
            var score = item.urls.map { DomainMatcher.matchScore(itemURL: $0, pageURL: pageURL) }.max() ?? 0
            if score == 0, !siteName.isEmpty, siteName.count >= 3 {
                let t = letters(item.title)
                if t == siteName || t.hasPrefix(siteName) || (t.count >= 4 && siteName.hasPrefix(t)) { score = 1 }
            }
            if score > 0 { scored.append((item, score)) }
        }
        // Codes saved for this exact site win; issuer-name / sibling-subdomain guesses only when there are none.
        if scored.contains(where: { DomainMatcher.isSameSite($0.score) }) {
            scored.removeAll { !DomainMatcher.isSameSite($0.score) }
        }
        scored.sort { a, b in
            if a.score != b.score { return a.score > b.score }
            return (a.item.lastUsedAt ?? .distantPast) > (b.item.lastUsedAt ?? .distantPast)
        }
        return scored.map(\.item)
    }

    /// Separate 2FA entries that probably belong to a login — best guess first.
    /// Signals: same website, same account e-mail, issuer name matching the site or title.
    func otpCandidates(for login: VaultItem) -> [(item: VaultItem, suggested: Bool)] {
        let letters: (String) -> String = { $0.lowercased().filter { $0.isLetter || $0.isNumber } }
        let siteNames = login.urls.compactMap { DomainMatcher.host(of: $0) }
            .map { String(DomainMatcher.registrableDomain($0).split(separator: ".").first ?? "").lowercased() }
            .filter { $0.count >= 3 }
        let titleWords = login.title.lowercased().split { !$0.isLetter && !$0.isNumber }.map(String.init).filter { $0.count >= 3 }
        var scored: [(VaultItem, Int)] = []
        for item in items where item.id != login.id && item.hasTOTP && item.kind == .otp {
            var score = 0
            for u in login.urls {
                let m = item.urls.map { DomainMatcher.matchScore(itemURL: $0, pageURL: u) }.max() ?? 0
                if DomainMatcher.isSameSite(m) { score = max(score, 6) }   // same site only, not sibling subdomains
            }
            let t = letters(item.title)
            if siteNames.contains(where: { t == $0 || t.hasPrefix($0) || (t.count >= 4 && $0.hasPrefix(t)) }) { score += 4 }
            if titleWords.contains(where: { t.contains($0) }) { score += 2 }
            if !login.username.isEmpty && item.username.caseInsensitiveCompare(login.username) == .orderedSame { score += 3 }
            scored.append((item, score))
        }
        scored.sort { $0.1 != $1.1 ? $0.1 > $1.1 : $0.0.title.localizedCaseInsensitiveCompare($1.0.title) == .orderedAscending }
        return scored.map { ($0.0, $0.1 >= 3) }
    }

    /// Moves a separate 2FA entry onto a login (so browser fill includes the code).
    func link(otp otpID: UUID, to loginID: UUID, removeSeparate: Bool) {
        guard let otp = item(otpID), var login = item(loginID) else { return }
        login.totpSecret = otp.totpSecret
        upsert(login)
        if removeSeparate { delete(otpID) }
    }

    /// Adds or updates a login captured in the browser. Returns true when something changed.
    @discardableResult
    func saveLogin(url: String, username: String, password: String, title: String?) -> Bool {
        guard isUnlocked, !password.isEmpty else { return false }
        if var existing = logins(for: url).first(where: { $0.username == username }) {
            guard existing.password != password else { return false }
            existing.password = password
            upsert(existing)
            return true
        }
        let host = DomainMatcher.host(of: url) ?? url
        var item = VaultItem(kind: .login, title: title?.isEmpty == false ? title! : host)
        item.username = username
        item.password = password
        if let comps = URLComponents(string: url), let scheme = comps.scheme, let h = comps.host {
            item.urls = ["\(scheme)://\(h)"]
        } else {
            item.urls = [url]
        }
        upsert(item)
        return true
    }

    func importItems(_ incoming: [VaultItem], replace: Bool) -> Int {
        guard isUnlocked else { return 0 }
        if replace {
            items = incoming
            commit()
            return incoming.count
        }
        var added = 0
        for item in incoming {
            if let idx = items.firstIndex(where: { $0.id == item.id }) {
                if item.updatedAt > items[idx].updatedAt { items[idx] = item; added += 1 }
                continue
            }
            let dup = items.contains {
                $0.kind == item.kind && $0.title == item.title && $0.username == item.username && $0.password == item.password
            }
            if !dup { items.append(item); added += 1 }
        }
        commit()
        return added
    }

    /// Opens another vault file (from a backup) with its own master password.
    func decryptExternal(_ other: VaultFile, password: String) async throws -> [VaultItem] {
        let vk = try await Self.unwrapKey(file: other, password: password)
        guard !other.payload.isEmpty else { return [] }
        guard let blob = Data(base64Encoded: other.payload) else { throw VaultCrypto.Failure.corrupt }
        let plain = try VaultCrypto.open(blob, key: vk, aad: Self.payloadAAD)
        return try JSONIO.decoder.decode([VaultItem].self, from: plain)
    }

    /// Replaces the vault on disk with a backup copy (it keeps the backup's master password).
    func replaceFile(with other: VaultFile) throws {
        lock()
        BiometricKeyStore.delete()
        try JSONIO.write(other, to: AppPaths.vaultFile, pretty: true)
        loadFile()
    }

    /// Adds 2FA accounts (e.g. from a Google Authenticator export) as "2FA Code" items.
    /// Skips HOTP and secrets that already exist in the vault. Returns how many were added.
    func importOTP(_ accounts: [OTPAccount]) -> Int {
        guard isUnlocked else { return 0 }
        let existing = Set(items.compactMap { TOTPConfig.parse($0.totpSecret)?.secret })
        var added = 0
        for a in accounts where !a.isHOTP && !existing.contains(a.secret) {
            var item = VaultItem(kind: .otp, title: a.issuer.isEmpty ? a.name : a.issuer)
            item.username = a.name
            item.totpSecret = OTPMigration.otpauthURI(a)
            item.tags = ["2fa"]
            items.append(item)
            added += 1
        }
        if added > 0 { commit() }
        return added
    }

    // MARK: Protected snippets

    func sealString(_ s: String) -> String? {
        guard let key else { return nil }
        return try? VaultCrypto.seal(Data(s.utf8), key: key, aad: Data("copia-snippet-v1".utf8)).base64EncodedString()
    }

    func openString(_ s: String) -> String? {
        guard let key, let blob = Data(base64Encoded: s),
              let plain = try? VaultCrypto.open(blob, key: key, aad: Data("copia-snippet-v1".utf8)) else { return nil }
        return String(data: plain, encoding: .utf8)
    }

    // MARK: Health

    struct Health {
        var weak: [VaultItem] = []
        var reused: [VaultItem] = []
        var old: [VaultItem] = []
        var total: Int { Set((weak + reused + old).map(\.id)).count }
    }

    var health: Health {
        var h = Health()
        let logins = items.filter { $0.kind == .login && !$0.password.isEmpty }
        let counts = Dictionary(grouping: logins, by: \.password).mapValues(\.count)
        let yearAgo = Date().addingTimeInterval(-365 * 86_400)
        for item in logins {
            if PasswordStrength.evaluate(item.password).score <= 1 { h.weak.append(item) }
            if (counts[item.password] ?? 0) > 1 { h.reused.append(item) }
            if (item.passwordChangedAt ?? item.createdAt) < yearAgo { h.old.append(item) }
        }
        return h
    }

    /// Locks after N minutes with no keyboard or mouse input at all — not N minutes without using the vault,
    /// so it never locks while you're working.
    private func checkAutoLock() {
        guard state == .unlocked, !settings.value.keepVaultUnlocked else { return }
        let minutes = settings.value.autoLockMinutes
        guard minutes > 0 else { return }
        let anyInput = CGEventType(rawValue: ~0)!
        let idle = CGEventSource.secondsSinceLastEventType(.combinedSessionState, eventType: anyInput)
        if idle > TimeInterval(minutes * 60) { lock() }
    }

    // MARK: Quick restart (updates / reinstalls)

    private static let resumeKey = "vaultResumeUntil"

    /// Called when Copia quits: if the vault is open, it may reopen without asking if Copia is back within 2 minutes.
    func rememberForQuickRestart() {
        let s = settings.value
        guard state == .unlocked, !s.requirePasswordOnLaunch, s.touchIDEnabled || s.keepVaultUnlocked else {
            UserDefaults.standard.removeObject(forKey: Self.resumeKey); return
        }
        UserDefaults.standard.set(Date().addingTimeInterval(120).timeIntervalSince1970, forKey: Self.resumeKey)
    }

    /// At launch: reopen silently after a quick restart (see rememberForQuickRestart).
    func resumeAfterQuickRestart() {
        let until = UserDefaults.standard.double(forKey: Self.resumeKey)
        UserDefaults.standard.removeObject(forKey: Self.resumeKey)
        guard until > Date().timeIntervalSince1970, state == .locked, !settings.value.requirePasswordOnLaunch,
              let data = BiometricKeyStore.retrieveSilently() else { return }
        if (try? open(with: SymmetricKey(data: data))) != nil {
            passwordUnlockedThisSession = true
            setUnlocked()
        }
    }
}
