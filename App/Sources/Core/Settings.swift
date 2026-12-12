import Foundation
import Observation

struct AppRef: Codable, Hashable, Identifiable {
    var bundleID: String
    var name: String
    var id: String { bundleID }
}

enum PanelPosition: String, Codable, CaseIterable, Identifiable {
    case cursor, center, lastPosition
    var id: String { rawValue }
    var label: String {
        switch self {
        case .cursor: return "Near mouse pointer"
        case .center: return "Center of screen"
        case .lastPosition: return "Where I last left it"
        }
    }
}

enum SensitiveHandling: String, Codable, CaseIterable, Identifiable {
    case keep, expire, skip
    var id: String { rawValue }
    var label: String {
        switch self {
        case .keep: return "Keep like any other item"
        case .expire: return "Keep briefly, then delete"
        case .skip: return "Never save"
        }
    }
}

enum SnippetExpandMode: String, Codable, CaseIterable, Identifiable {
    case instant, delimiter, manual
    var id: String { rawValue }
    var label: String {
        switch self {
        case .instant: return "Instantly when the keyword matches"
        case .delimiter: return "After I type a space or punctuation"
        case .manual: return "Only when I press ⇥ or ↩"
        }
    }
}

enum BackupFrequency: String, Codable, CaseIterable, Identifiable {
    case daily, weekly
    var id: String { rawValue }
    var interval: TimeInterval { self == .daily ? 86_400 : 7 * 86_400 }
    var label: String { self == .daily ? "Daily" : "Weekly" }
}

enum BackupMode: String, Codable, CaseIterable, Identifiable {
    case combined, separate
    var id: String { rawValue }
    var label: String { self == .combined ? "One combined file" : "Separate file per section" }
}

struct AppSettings: Codable, Equatable {
    // General
    var theme: ThemeID = .system
    var showInDock = false
    var panelPosition: PanelPosition = .cursor
    var hotkeyClipboard: KeyCombo = .defaultClipboard
    var hotkeyVault: KeyCombo = .defaultVault
    var hotkeySnippets: KeyCombo = .defaultSnippets
    var hotkeyCodes: KeyCombo = .defaultCodes
    var onboardingDone = false
    var lastPanelOrigin: [Double]? = nil

    // Clipboard
    var historyLimit = 200
    var captureImages = true
    var maxImageMB = 10
    var captureRichText = true
    var captureFiles = true
    var pasteDirectly = true
    var pinnedOnTop = true
    var menuItemCount = 20
    var showPreviewPane = true
    var clearUnpinnedOnQuit = false
    var sensitiveHandling: SensitiveHandling = .expire
    var sensitiveExpirySeconds = 300
    var ignoredApps: [AppRef] = AppSettings.defaultIgnoredApps

    // Snippets
    var snippetsEnabled = true
    var snippetTrigger = "///"
    var acceptWithTab = true
    var acceptWithReturn = true
    var expandOnDelimiter = true
    var snippetExpandMode: SnippetExpandMode = .delimiter
    var snippetDisabledApps: [AppRef] = []

    // Vault
    var autoLockMinutes = 15
    var lockOnSleep = true
    var touchIDEnabled = false
    var requirePasswordOnLaunch = false
    var keepVaultUnlocked = false
    var quickUnlockOffered = false
    var clipboardClearSeconds = 30
    var generator = GeneratorOptions()

    // Browser
    var browserIntegrationEnabled = true

    // Backup
    var autoBackupEnabled = true
    var backupFrequency: BackupFrequency = .daily
    var backupFolderPath: String? = nil
    var backupKeepCount = 10
    var backupMode: BackupMode = .combined
    var includeImagesInBackup = false
    var qrBackupEnabled = true
    var lastBackupAt: Date? = nil

    static let defaultIgnoredApps: [AppRef] = [
        AppRef(bundleID: "com.apple.keychainaccess", name: "Keychain Access"),
        AppRef(bundleID: "com.apple.Passwords", name: "Passwords"),
        AppRef(bundleID: "com.1password.1password", name: "1Password"),
        AppRef(bundleID: "com.bitwarden.desktop", name: "Bitwarden")
    ]

    static let historyPresets = [20, 50, 100, 200, 500, 1000, 2000]

    init() {}

    init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        let d = AppSettings()
        theme = c.value(.theme, d.theme)
        showInDock = c.value(.showInDock, d.showInDock)
        panelPosition = c.value(.panelPosition, d.panelPosition)
        hotkeyClipboard = c.value(.hotkeyClipboard, d.hotkeyClipboard)
        hotkeyVault = c.value(.hotkeyVault, d.hotkeyVault)
        hotkeySnippets = c.value(.hotkeySnippets, d.hotkeySnippets)
        hotkeyCodes = c.value(.hotkeyCodes, d.hotkeyCodes)
        onboardingDone = c.value(.onboardingDone, d.onboardingDone)
        lastPanelOrigin = c.value(.lastPanelOrigin, d.lastPanelOrigin)
        historyLimit = c.value(.historyLimit, d.historyLimit)
        captureImages = c.value(.captureImages, d.captureImages)
        maxImageMB = c.value(.maxImageMB, d.maxImageMB)
        captureRichText = c.value(.captureRichText, d.captureRichText)
        captureFiles = c.value(.captureFiles, d.captureFiles)
        pasteDirectly = c.value(.pasteDirectly, d.pasteDirectly)
        pinnedOnTop = c.value(.pinnedOnTop, d.pinnedOnTop)
        menuItemCount = c.value(.menuItemCount, d.menuItemCount)
        showPreviewPane = c.value(.showPreviewPane, d.showPreviewPane)
        clearUnpinnedOnQuit = c.value(.clearUnpinnedOnQuit, d.clearUnpinnedOnQuit)
        sensitiveHandling = c.value(.sensitiveHandling, d.sensitiveHandling)
        sensitiveExpirySeconds = c.value(.sensitiveExpirySeconds, d.sensitiveExpirySeconds)
        ignoredApps = c.value(.ignoredApps, d.ignoredApps)
        snippetsEnabled = c.value(.snippetsEnabled, d.snippetsEnabled)
        snippetTrigger = c.value(.snippetTrigger, d.snippetTrigger)
        acceptWithTab = c.value(.acceptWithTab, d.acceptWithTab)
        acceptWithReturn = c.value(.acceptWithReturn, d.acceptWithReturn)
        expandOnDelimiter = c.value(.expandOnDelimiter, d.expandOnDelimiter)
        snippetExpandMode = c.value(.snippetExpandMode, expandOnDelimiter ? .delimiter : .manual)
        snippetDisabledApps = c.value(.snippetDisabledApps, d.snippetDisabledApps)
        autoLockMinutes = c.value(.autoLockMinutes, d.autoLockMinutes)
        lockOnSleep = c.value(.lockOnSleep, d.lockOnSleep)
        touchIDEnabled = c.value(.touchIDEnabled, d.touchIDEnabled)
        requirePasswordOnLaunch = c.value(.requirePasswordOnLaunch, d.requirePasswordOnLaunch)
        keepVaultUnlocked = c.value(.keepVaultUnlocked, d.keepVaultUnlocked)
        quickUnlockOffered = c.value(.quickUnlockOffered, d.quickUnlockOffered)
        clipboardClearSeconds = c.value(.clipboardClearSeconds, d.clipboardClearSeconds)
        generator = c.value(.generator, d.generator)
        browserIntegrationEnabled = c.value(.browserIntegrationEnabled, d.browserIntegrationEnabled)
        autoBackupEnabled = c.value(.autoBackupEnabled, d.autoBackupEnabled)
        backupFrequency = c.value(.backupFrequency, d.backupFrequency)
        backupFolderPath = c.value(.backupFolderPath, d.backupFolderPath)
        backupKeepCount = c.value(.backupKeepCount, d.backupKeepCount)
        backupMode = c.value(.backupMode, d.backupMode)
        includeImagesInBackup = c.value(.includeImagesInBackup, d.includeImagesInBackup)
        qrBackupEnabled = c.value(.qrBackupEnabled, d.qrBackupEnabled)
        lastBackupAt = c.value(.lastBackupAt, d.lastBackupAt)
    }

    var backupFolder: URL {
        if let p = backupFolderPath, !p.isEmpty { return URL(fileURLWithPath: p, isDirectory: true) }
        return AppPaths.defaultBackupFolder
    }
}

@MainActor
@Observable
final class SettingsStore {
    var value: AppSettings {
        didSet {
            guard value != oldValue else { return }
            saver.schedule()
            onChange?(oldValue, value)
        }
    }

    /// Called after every change with (old, new) so services can react (hotkeys, trigger, theme…).
    @ObservationIgnored var onChange: ((AppSettings, AppSettings) -> Void)?
    @ObservationIgnored private lazy var saver = DebouncedSaver { [weak self] in self?.save() }

    init() {
        if let loaded = try? JSONIO.read(AppSettings.self, from: AppPaths.settingsFile) {
            value = loaded
        } else {
            value = AppSettings()
        }
    }

    func save() {
        try? JSONIO.write(value, to: AppPaths.settingsFile, pretty: true)
    }

    func flush() { saver.flush() }
}
