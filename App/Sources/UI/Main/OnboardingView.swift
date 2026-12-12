import SwiftUI

/// First-run tour: what Copia does, the one permission it needs, and the shortcuts to remember.
struct OnboardingView: View {
    @Bindable var env: AppEnvironment
    @Environment(\.theme) private var theme
    @State private var step = 0

    var body: some View {
        VStack(spacing: 0) {
            Group {
                switch step {
                case 0: welcome
                case 1: permission
                case 2: snippets
                default: done
                }
            }
            .frame(maxWidth: .infinity, maxHeight: .infinity)
            .padding(28)

            HStack {
                HStack(spacing: 6) {
                    ForEach(0..<4) { i in Capsule().fill(i == step ? theme.accent : theme.border).frame(width: i == step ? 18 : 6, height: 6) }
                }
                Spacer()
                if step > 0 { Button("Back") { step -= 1 }.buttonStyle(SecondaryButtonStyle()) }
                Button(step == 3 ? "Start using Copia" : "Continue") {
                    if step == 3 { finish() } else { step += 1 }
                }
                .buttonStyle(PrimaryButtonStyle())
                .keyboardShortcut(.defaultAction)
            }
            .padding(20)
            .background(theme.sidebar)
        }
        .frame(width: 600, height: 470)
        .background(theme.background)
        .animation(.easeInOut(duration: 0.2), value: step)
    }

    private var welcome: some View {
        VStack(spacing: 18) {
            AppLogo(size: 84)
            Text("Welcome to Copia").font(theme.font(size: 26, weight: .bold, design: .rounded)).foregroundStyle(theme.text)
            Text("Everything you copy, type often, or need to keep secret — one shortcut away, and never leaving your Mac.")
                .font(theme.font(size: 13)).foregroundStyle(theme.textSecondary).multilineTextAlignment(.center).frame(maxWidth: 420)
            HStack(spacing: 12) {
                feature("doc.on.clipboard", "Clipboard", "Text, images, files. Pin, tag, search.")
                feature("text.badge.plus", "Snippets", "Type \(env.settings.value.snippetTrigger) + keyword anywhere.")
                feature("lock.shield", "Vault", "Passwords, 2FA codes, cards. AES-256.")
            }
        }
    }

    private func feature(_ symbol: String, _ title: String, _ text: String) -> some View {
        VStack(spacing: 8) {
            Image(systemName: symbol).font(theme.font(size: 22)).foregroundStyle(theme.accent)
            Text(title).font(theme.font(size: 13, weight: .semibold)).foregroundStyle(theme.text)
            Text(text).font(theme.font(size: 11)).foregroundStyle(theme.textSecondary).multilineTextAlignment(.center)
        }
        .frame(width: 160, height: 120)
        .background(RoundedRectangle(cornerRadius: 12).fill(theme.surface))
        .overlay(RoundedRectangle(cornerRadius: 12).stroke(theme.border))
    }

    private var permission: some View {
        VStack(spacing: 18) {
            Image(systemName: env.permissions.accessibilityGranted ? "checkmark.seal.fill" : "hand.raised.fill")
                .font(theme.font(size: 44)).foregroundStyle(env.permissions.accessibilityGranted ? theme.success : theme.accent)
            Text("One permission").font(theme.font(size: 22, weight: .bold, design: .rounded)).foregroundStyle(theme.text)
            Text("Copia needs Accessibility access to paste into the app you're using and to expand snippets as you type. It never records or sends your keystrokes — it only reacts to your trigger.")
                .font(theme.font(size: 13)).foregroundStyle(theme.textSecondary).multilineTextAlignment(.center).frame(maxWidth: 440)
            if env.permissions.accessibilityGranted {
                Label("Access granted", systemImage: "checkmark.circle.fill").foregroundStyle(theme.success).font(theme.font(size: 13, weight: .semibold))
            } else {
                Button("Open System Settings") { env.permissions.request() }.buttonStyle(PrimaryButtonStyle())
                Text("Turn on Copia in Privacy & Security → Accessibility. This screen updates by itself.")
                    .font(theme.font(size: 11)).foregroundStyle(theme.textTertiary)
            }
        }
    }

    private var snippets: some View {
        VStack(alignment: .leading, spacing: 14) {
            Text("Remember these").font(theme.font(size: 22, weight: .bold, design: .rounded)).foregroundStyle(theme.text)
            shortcut(env.settings.value.hotkeyClipboard.display, "Open clipboard history — ↩ pastes, ⇧↩ pastes plain text, ⌘1–9 quick paste")
            shortcut(env.settings.value.hotkeySnippets.display, "Search snippets")
            shortcut(env.settings.value.hotkeyVault.display, "Vault — copy a password, 2FA code, or fill a login")
            shortcut("\(env.settings.value.snippetTrigger)mb ⇥", "Expand a snippet anywhere (change the trigger in Settings)")
            shortcut("⌘K", "In the panel: actions — transforms, OCR, save as snippet")
            Text("All shortcuts can be changed in Settings → General.").font(theme.font(size: 11.5)).foregroundStyle(theme.textTertiary)
        }
        .frame(maxWidth: 480)
    }

    private func shortcut(_ key: String, _ text: String) -> some View {
        HStack(spacing: 12) {
            Text(key).font(theme.font(size: 13, weight: .semibold, design: .rounded)).foregroundStyle(theme.accent)
                .frame(width: 92, alignment: .leading)
                .padding(.vertical, 5).padding(.horizontal, 8)
                .background(RoundedRectangle(cornerRadius: 7).fill(theme.accentSoft))
            Text(text).font(theme.font(size: 12.5)).foregroundStyle(theme.text)
        }
    }

    private var done: some View {
        VStack(spacing: 16) {
            Text("Pick a look").font(theme.font(size: 22, weight: .bold, design: .rounded)).foregroundStyle(theme.text)
            HStack(spacing: 10) {
                ForEach(ThemeID.allCases) { id in
                    Button { env.settings.value.theme = id } label: {
                        VStack(spacing: 6) {
                            let t = Theme.resolve(id, systemDark: false)
                            RoundedRectangle(cornerRadius: 10)
                                .fill(id == .system ? AnyShapeStyle(LinearGradient(colors: [Theme.folio.background, Theme.aurora.background], startPoint: .leading, endPoint: .trailing)) : AnyShapeStyle(t.background))
                                .overlay(Circle().fill(t.accent).frame(width: 18))
                                .frame(width: 88, height: 60)
                                .overlay(RoundedRectangle(cornerRadius: 10).stroke(env.settings.value.theme == id ? theme.accent : theme.border, lineWidth: env.settings.value.theme == id ? 2 : 1))
                            Text(id.label).font(theme.font(size: 11.5, weight: .medium)).foregroundStyle(theme.text)
                        }
                    }.buttonStyle(.plain)
                }
            }
            Text("Copia lives in your menu bar. Your first backup goes to Documents/Copia Backups.")
                .font(theme.font(size: 12)).foregroundStyle(theme.textSecondary).multilineTextAlignment(.center)
        }
    }

    private func finish() {
        env.settings.value.onboardingDone = true
        env.showOnboarding = false
    }
}
