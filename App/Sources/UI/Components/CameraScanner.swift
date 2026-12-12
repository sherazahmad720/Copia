import SwiftUI
import AVFoundation
import Vision

/// Live camera QR scanner (built-in FaceTime camera or Continuity Camera).
/// Calls `onPayload` once for every distinct QR payload it sees.
struct CameraScannerView: NSViewRepresentable {
    let onPayload: (String) -> Void
    let onError: (String) -> Void

    func makeNSView(context: Context) -> ScannerNSView {
        let v = ScannerNSView()
        v.onPayload = onPayload
        v.onError = onError
        v.start()
        return v
    }

    func updateNSView(_ nsView: ScannerNSView, context: Context) {}

    static func dismantleNSView(_ nsView: ScannerNSView, coordinator: ()) { nsView.stop() }
}

final class ScannerNSView: NSView, AVCaptureVideoDataOutputSampleBufferDelegate {
    var onPayload: ((String) -> Void)?
    var onError: ((String) -> Void)?
    private let session = AVCaptureSession()
    private let queue = DispatchQueue(label: "copia.qr.scan")
    private var preview: AVCaptureVideoPreviewLayer?
    private var seen = Set<String>()
    private var lastScan = Date.distantPast

    override init(frame: NSRect) {
        super.init(frame: frame)
        wantsLayer = true
        layer?.backgroundColor = NSColor.black.cgColor
    }

    required init?(coder: NSCoder) { fatalError() }

    func start() {
        switch AVCaptureDevice.authorizationStatus(for: .video) {
        case .authorized: configure()
        case .notDetermined:
            AVCaptureDevice.requestAccess(for: .video) { ok in
                DispatchQueue.main.async { ok ? self.configure() : self.onError?("Camera access was denied. Allow it in System Settings → Privacy & Security → Camera.") }
            }
        default:
            onError?("Camera access is off. Allow Copia in System Settings → Privacy & Security → Camera.")
        }
    }

    private func configure() {
        guard let device = AVCaptureDevice.default(for: .video), let input = try? AVCaptureDeviceInput(device: device) else {
            onError?("No camera found. Use “Choose image…” instead.")
            return
        }
        session.beginConfiguration()
        session.sessionPreset = .high
        if session.canAddInput(input) { session.addInput(input) }
        let output = AVCaptureVideoDataOutput()
        output.alwaysDiscardsLateVideoFrames = true
        output.setSampleBufferDelegate(self, queue: queue)
        if session.canAddOutput(output) { session.addOutput(output) }
        session.commitConfiguration()

        let layer = AVCaptureVideoPreviewLayer(session: session)
        layer.videoGravity = .resizeAspectFill
        layer.frame = bounds
        layer.autoresizingMask = [.layerWidthSizable, .layerHeightSizable]
        self.layer?.addSublayer(layer)
        preview = layer
        queue.async { self.session.startRunning() }
    }

    func stop() {
        queue.async { if self.session.isRunning { self.session.stopRunning() } }
    }

    override func layout() {
        super.layout()
        preview?.frame = bounds
    }

    func captureOutput(_ output: AVCaptureOutput, didOutput sampleBuffer: CMSampleBuffer, from connection: AVCaptureConnection) {
        guard Date().timeIntervalSince(lastScan) > 0.25, let pixels = CMSampleBufferGetImageBuffer(sampleBuffer) else { return }
        lastScan = Date()
        let request = VNDetectBarcodesRequest()
        request.symbologies = [.qr]
        try? VNImageRequestHandler(cvPixelBuffer: pixels, options: [:]).perform([request])
        for payload in (request.results ?? []).compactMap(\.payloadStringValue) where !seen.contains(payload) {
            seen.insert(payload)
            DispatchQueue.main.async { self.onPayload?(payload) }
        }
    }
}

enum QRReader {
    /// All QR payloads found in an image file or image data.
    static func payloads(in image: NSImage) async -> [String] {
        guard let cg = image.cgImage(forProposedRect: nil, context: nil, hints: nil) else { return [] }
        return await Task.detached(priority: .userInitiated) { () -> [String] in
            let request = VNDetectBarcodesRequest()
            request.symbologies = [.qr]
            try? VNImageRequestHandler(cgImage: cg).perform([request])
            return (request.results ?? []).compactMap(\.payloadStringValue)
        }.value
    }
}
