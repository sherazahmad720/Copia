import Foundation
import Observation

private struct ClipboardFile: Codable {
    var version = 1
    var items: [ClipItem]
}

@MainActor
@Observable
final class ClipboardStore {
    /// Newest first. Display ordering (pinned on top) is applied by `ordered`.
    private(set) var items: [ClipItem] = []
    /// Bumped on every mutation so views can cheaply observe.
    private(set) var revision = 0

    @ObservationIgnored var limitProvider: () -> Int = { 200 }
    @ObservationIgnored var pinnedOnTopProvider: () -> Bool = { true }
    @ObservationIgnored private lazy var saver = DebouncedSaver(delay: 0.8) { [weak self] in self?.save() }
    @ObservationIgnored private var expiryTimer: Timer?

    init() {
        load()
        expiryTimer = Timer.scheduledTimer(withTimeInterval: 15, repeats: true) { [weak self] _ in
            Task { @MainActor in self?.removeExpired() }
        }
    }

    // MARK: Persistence

    private func load() {
        if let file = try? JSONIO.read(ClipboardFile.self, from: AppPaths.clipboardFile) {
            items = file.items
        }
        removeExpired()
        ImageStore.sweep(keeping: Set(items.compactMap(\.imageFile)))
    }

    func save() {
        try? JSONIO.write(ClipboardFile(items: items), to: AppPaths.clipboardFile)
    }

    func flush() { saver.flush() }

    private func changed() {
        revision &+= 1
        saver.schedule()
    }

    // MARK: Queries

    var ordered: [ClipItem] {
        guard pinnedOnTopProvider() else { return items }
        let pinned = items.filter(\.isPinned).sorted { ($0.pinnedAt ?? $0.copiedAt) < ($1.pinnedAt ?? $1.copiedAt) }
        return pinned + items.filter { !$0.isPinned }
    }

    func filtered(query: String, filter: ClipFilter) -> [ClipItem] {
        let q = query.trimmingCharacters(in: .whitespaces)
        return ordered.filter { filter.accepts($0) && $0.matches(q) }
    }

    var allTags: [String] {
        Array(Set(items.flatMap(\.tags))).sorted { $0.localizedCaseInsensitiveCompare($1) == .orderedAscending }
    }

    func item(_ id: UUID) -> ClipItem? { items.first { $0.id == id } }

    var imageBytes: Int64 { Int64(items.compactMap(\.imageBytes).reduce(0, +)) }

    // MARK: Mutations

    /// Inserts a freshly captured item, de-duplicating by content hash.
    func insert(_ new: ClipItem) {
        if let idx = items.firstIndex(where: { $0.hash == new.hash }) {
            var existing = items.remove(at: idx)
            existing.copiedAt = Date()
            existing.sourceBundleID = new.sourceBundleID ?? existing.sourceBundleID
            existing.sourceAppName = new.sourceAppName ?? existing.sourceAppName
            if new.isSensitive { existing.isSensitive = true; existing.expiresAt = new.expiresAt }
            if let f = new.imageFile, f != existing.imageFile { ImageStore.delete(f) }
            items.insert(existing, at: 0)
        } else {
            items.insert(new, at: 0)
        }
        trim()
        changed()
    }

    /// Moves an item to the top after it was pasted/copied from Copia.
    func markUsed(_ id: UUID) {
        guard let idx = items.firstIndex(where: { $0.id == id }) else { return }
        var item = items.remove(at: idx)
        item.copiedAt = Date()
        item.useCount += 1
        items.insert(item, at: 0)
        changed()
    }

    func update(_ id: UUID, _ mutate: (inout ClipItem) -> Void) {
        guard let idx = items.firstIndex(where: { $0.id == id }) else { return }
        mutate(&items[idx])
        changed()
    }

    func togglePin(_ id: UUID) {
        update(id) {
            $0.isPinned.toggle()
            $0.pinnedAt = $0.isPinned ? Date() : nil
            if $0.isPinned { $0.expiresAt = nil }
        }
    }

    func setTags(_ id: UUID, _ tags: [String]) {
        let clean = Array(NSOrderedSet(array: tags.map { $0.trimmingCharacters(in: .whitespaces).lowercased() }
            .filter { !$0.isEmpty })) as? [String] ?? []
        update(id) { $0.tags = clean }
    }

    func delete(_ ids: Set<UUID>) {
        for item in items where ids.contains(item.id) {
            if let f = item.imageFile { ImageStore.delete(f) }
        }
        items.removeAll { ids.contains($0.id) }
        changed()
    }

    func clear(keepPinned: Bool = true) {
        let removed = items.filter { !keepPinned || !$0.isPinned }
        delete(Set(removed.map(\.id)))
    }

    func trim() {
        let limit = max(1, limitProvider())
        let unpinned = items.filter { !$0.isPinned }
        guard unpinned.count > limit else { return }
        let drop = unpinned.sorted { $0.copiedAt > $1.copiedAt }.dropFirst(limit)
        let ids = Set(drop.map(\.id))
        for item in items where ids.contains(item.id) {
            if let f = item.imageFile { ImageStore.delete(f) }
        }
        items.removeAll { ids.contains($0.id) }
    }

    func applyLimit() {
        let before = items.count
        trim()
        if items.count != before { changed() }
    }

    private func removeExpired() {
        let now = Date()
        let expired = items.filter { !$0.isPinned && ($0.expiresAt.map { $0 <= now } ?? false) }
        if !expired.isEmpty { delete(Set(expired.map(\.id))) }
    }

    // MARK: Import

    func importItems(_ incoming: [ClipItem], replace: Bool) {
        if replace {
            for item in items { if let f = item.imageFile { ImageStore.delete(f) } }
            items = incoming
        } else {
            let known = Set(items.map(\.hash))
            items.append(contentsOf: incoming.filter { !known.contains($0.hash) })
            items.sort { $0.copiedAt > $1.copiedAt }
        }
        trim()
        changed()
    }
}
