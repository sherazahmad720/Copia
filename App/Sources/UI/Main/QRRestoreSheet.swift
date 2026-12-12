import SwiftUI
import AppKit
import UniformTypeIdentifiers

/// Rebuilds a backup from its QR codes: the saved PDF, photos of the printed pages, or the camera.
/// Codes can arrive in any order; once all are in, the normal restore options (merge / replace) appear.
struct QRRestoreSheet: View {
    @Bindable var env: AppEnvironment
    @Environment(\.theme) private var theme
    @Environment(\.dismiss) private var dismiss
    @State private var assembler = QRBackup.Assembler()
    @State private var have = 0
    @State private var total = 0
    @State private var scanning = false
    @State private var message: String?
    @State private var working = false

    var body: some View {
        VStack(alignment: .leading, spacing: 16) {
            HStack {
                Text("Restore from QR backup").font(theme.display(20)).foregroundStyle(theme.text)
                    .textCase(theme.displayUppercase ? .uppercase : nil)
                Spacer()
                Button("Close") { dismiss() }.buttonStyle(SecondaryButtonStyle())
            }
            Text("Choose the QR backup PDF (or photos of the printed pages), or hold the pages up to your Mac's camera. Codes can be scanned in any order.")
                .font(theme.font(size: 12.5)).foregroundStyle(theme.textSecondary).fixedSize(horizontal: false, vertical: true)

            HStack {
                Button { choose() } label: { Label("Choose PDF or photos…", systemImage: "doc.viewfinder") }
                    .buttonStyle(PrimaryButtonStyle())
                Button { scanning.toggle() } label: { Label(scanning ? "Stop camera" : "Scan with camera", systemImage: "camera.viewfinder") }
                    .buttonStyle(SecondaryButtonStyle())
                if working { ProgressView().controlSize(.small) }
            }

            if scanning {
                CameraScannerView(onPayload: { add([$0]) }, onError: { message = $0; scanning = false })
                    .frame(height: 220)
                    .clipShape(RoundedRectangle(cornerRadius: theme.cardRadius))
                    .overlay(RoundedRectangle(cornerRadius: theme.cardRadius).stroke(theme.accent, lineWidth: 2))
            }

            Card {
                VStack(alignment: .leading, spacing: 8) {
                    HStack {
                        Text(total == 0 ? "No codes scanned yet" : "\(have) of \(total) codes")
                            .font(theme.font(size: 14, weight: .semibold)).foregroundStyle(theme.text)
                        Spacer()
                        if total > 0 && have == total {
                            Label("Complete", systemImage: "checkmark.seal.fill").foregroundStyle(theme.success)
                                .font(theme.font(size: 12, weight: .semibold))
                        }
                    }
                    ProgressView(value: Double(have), total: Double(max(total, 1))).tint(theme.accent)
                    if let message { Text(message).font(theme.font(size: 11.5)).foregroundStyle(theme.textSecondary) }
                }
            }

            Spacer()
            HStack {
                Spacer()
                Button("Continue to restore…") { finish() }
                    .buttonStyle(PrimaryButtonStyle())
                    .disabled(!(total > 0 && have == total))
            }
        }
        .padding(22)
        .frame(width: 560, height: scanning ? 600 : 420)
        .background(ThemedBackdrop())
    }

    private func add(_ payloads: [String]) {
        var accepted = 0, foreign = 0
        for p in payloads {
            if assembler.add(p) { accepted += 1 } else if p.hasPrefix(QRBackup.prefix) { foreign += 1 }
        }
        have = assembler.progress.have
        total = assembler.progress.total
        if foreign > 0 { message = "Skipped \(foreign) code(s) from a different backup." }
        else if accepted == 0 && !payloads.isEmpty { message = "That isn't a Copia QR backup code." }
        else if total > 0 && have < total { message = "Keep going — \(total - have) more." }
        else if have == total && total > 0 { message = "All codes found." }
    }

    private func choose() {
        let panel = NSOpenPanel()
        panel.allowedContentTypes = [.pdf, .image]
        panel.allowsMultipleSelection = true
        panel.directoryURL = env.settings.value.backupFolder
        guard panel.runModal() == .OK else { return }
        working = true
        Task {
            for url in panel.urls { add(await QRBackup.readPayloads(from: url)) }
            working = false
            if total == 0 { message = "No Copia QR codes found in that file." }
        }
    }

    private func finish() {
        do {
            env.pendingRestore = try assembler.backup()
            dismiss()
            env.openSettings(.backup)
        } catch {
            message = error.localizedDescription
        }
    }
}
