import SwiftUI
import AppKit

/// Shows 2FA accounts as Google-Authenticator-compatible transfer QR codes:
/// scan them into Authenticator on a phone, or print / save a PDF as a paper backup.
/// Copia itself can re-import them (Vault → Import → 2FA codes).
struct QRBackupSheet: View {
    let env: AppEnvironment
    @Environment(\.theme) private var theme
    @Environment(\.dismiss) private var dismiss
    @State private var password = ""
    @State private var verified = false
    @State private var error: String?
    @State private var page = 0
    @State private var payloads: [String] = []
    @State private var count = 0

    var body: some View {
        VStack(spacing: 16) {
            HStack {
                Text("2FA backup as QR").font(theme.display(20)).foregroundStyle(theme.text)
                    .textCase(theme.displayUppercase ? .uppercase : nil)
                Spacer()
                Button("Close") { dismiss() }.buttonStyle(SecondaryButtonStyle())
            }
            if !env.vault.isUnlocked {
                EmptyState(symbol: "lock.fill", title: "Unlock your vault first")
            } else if !verified {
                Spacer()
                Image(systemName: "qrcode").font(theme.font(size: 40)).foregroundStyle(theme.accent)
                Text("These QR codes contain your 2FA secrets. Anyone who scans them can generate your codes.\nConfirm your master password to show them.")
                    .font(theme.font(size: 12.5)).foregroundStyle(theme.textSecondary).multilineTextAlignment(.center)
                HStack {
                    SecureField("Master password", text: $password).textFieldStyle(.roundedBorder).frame(width: 240).onSubmit(verify)
                    Button("Show QR codes") { verify() }.buttonStyle(PrimaryButtonStyle()).disabled(password.isEmpty)
                }
                if let error { Text(error).font(theme.font(size: 12)).foregroundStyle(theme.danger) }
                Spacer()
            } else if payloads.isEmpty {
                EmptyState(symbol: "clock.badge.checkmark", title: "No 2FA codes to back up")
            } else {
                Text("\(count) accounts · QR \(page + 1) of \(payloads.count)")
                    .font(theme.font(size: 12.5, weight: .semibold)).foregroundStyle(theme.textSecondary)
                if let img = QRCode.image(payloads[page], size: 300) {
                    Image(nsImage: img).interpolation(.none).resizable().frame(width: 300, height: 300)
                        .padding(12).background(Color.white).clipShape(RoundedRectangle(cornerRadius: 10))
                }
                HStack {
                    Button { page = max(0, page - 1) } label: { Image(systemName: "chevron.left") }
                        .buttonStyle(SecondaryButtonStyle()).disabled(page == 0)
                    Button { page = min(payloads.count - 1, page + 1) } label: { Image(systemName: "chevron.right") }
                        .buttonStyle(SecondaryButtonStyle()).disabled(page >= payloads.count - 1)
                    Spacer().frame(width: 20)
                    Button { savePDF() } label: { Label("Save / print PDF…", systemImage: "printer") }.buttonStyle(SecondaryButtonStyle())
                }
                Text("To move to your phone: Google Authenticator → + → Scan a QR code (or Transfer accounts → Import accounts).")
                    .font(theme.font(size: 11)).foregroundStyle(theme.textTertiary).multilineTextAlignment(.center)
            }
        }
        .padding(22)
        .frame(width: 520, height: 600)
        .background(ThemedBackdrop())
    }

    private var accounts: [OTPAccount] {
        env.vault.items.compactMap { item -> OTPAccount? in
            guard item.hasTOTP else { return nil }
            if let parsed = OTPMigration.parse(item.totpSecret).first {
                var a = parsed
                if a.issuer.isEmpty { a.issuer = item.title }
                if a.name.isEmpty { a.name = item.username.isEmpty ? item.title : item.username }
                return a
            }
            guard let cfg = TOTPConfig.parse(item.totpSecret) else { return nil }
            return OTPAccount(issuer: item.title, name: item.username.isEmpty ? item.title : item.username, secret: cfg.secret,
                              algorithm: cfg.algorithm, digits: cfg.digits, period: cfg.period, isHOTP: false, counter: 0)
        }
    }

    private func verify() {
        Task {
            if await env.vault.verify(password: password) {
                let list = accounts
                count = list.count
                payloads = OTPMigration.migrationURIs(for: list, batchSize: 8)
                verified = true
                password = ""
            } else {
                error = "Wrong master password."
            }
        }
    }

    private func savePDF() {
        let save = NSSavePanel()
        save.nameFieldStringValue = "Copia 2FA backup.pdf"
        save.allowedContentTypes = [.pdf]
        guard save.runModal() == .OK, let url = save.url else { return }
        var mediaBox = CGRect(x: 0, y: 0, width: 612, height: 792)  // US Letter; fits A4 too
        guard let ctx = CGContext(url as CFURL, mediaBox: &mediaBox, nil) else { return }
        for (i, payload) in payloads.enumerated() {
            ctx.beginPDFPage(nil)
            let ns = NSGraphicsContext(cgContext: ctx, flipped: false)
            NSGraphicsContext.saveGraphicsState()
            NSGraphicsContext.current = ns
            let title = "Copia — 2FA backup  ·  QR \(i + 1) of \(payloads.count)  ·  \(Date().formatted(date: .abbreviated, time: .omitted))"
            (title as NSString).draw(at: NSPoint(x: 72, y: 720), withAttributes: [.font: NSFont.boldSystemFont(ofSize: 14)])
            ("Keep this page private. Scan with Google Authenticator or Copia (Vault → Import → 2FA codes)." as NSString)
                .draw(at: NSPoint(x: 72, y: 698), withAttributes: [.font: NSFont.systemFont(ofSize: 10), .foregroundColor: NSColor.darkGray])
            if let img = QRCode.image(payload, size: 420) {
                img.draw(in: NSRect(x: 96, y: 220, width: 420, height: 420))
            }
            NSGraphicsContext.restoreGraphicsState()
            ctx.endPDFPage()
        }
        ctx.closePDF()
        NSWorkspace.shared.activateFileViewerSelecting([url])
    }
}
