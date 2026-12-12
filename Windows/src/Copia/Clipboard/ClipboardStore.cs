using System.IO;
using System.Windows.Media.Imaging;
using Copia.Core;

namespace Copia.Clipboard;

/// Clipboard history (newest first). Same clipboard.json format as the Mac app.
public sealed class ClipboardStore
{
    private sealed class FileShape { public int Version { get; set; } = 1; public List<ClipItem> Items { get; set; } = new(); }

    private readonly List<ClipItem> _items = new();
    private readonly DebouncedSaver _saver;
    private readonly System.Windows.Threading.DispatcherTimer _expiry;

    public Func<int> LimitProvider { get; set; } = () => 200;
    public Func<bool> PinnedOnTopProvider { get; set; } = () => true;

    /// Raised after every mutation.
    public event Action? Changed;
    public int Revision { get; private set; }

    public ClipboardStore()
    {
        try { var f = Json.Read<FileShape>(AppPaths.ClipboardFile); if (f != null) _items.AddRange(f.Items); } catch { }
        _saver = new DebouncedSaver(Save, 800);
        RemoveExpired();
        ImageStore.Sweep(_items.Where(i => i.ImageFile != null).Select(i => i.ImageFile!).ToHashSet());
        _expiry = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(15) };
        _expiry.Tick += (_, _) => RemoveExpired();
        _expiry.Start();
    }

    public IReadOnlyList<ClipItem> Items => _items;

    public void Save() => Json.Write(AppPaths.ClipboardFile, new FileShape { Items = _items });
    public void Flush() => _saver.Flush();

    private void OnChanged()
    {
        Revision++;
        _saver.Schedule();
        Changed?.Invoke();
    }

    public List<ClipItem> Ordered()
    {
        if (!PinnedOnTopProvider()) return _items.ToList();
        var pinned = _items.Where(i => i.IsPinned).OrderBy(i => i.PinnedAt ?? i.CopiedAt);
        return pinned.Concat(_items.Where(i => !i.IsPinned)).ToList();
    }

    public List<ClipItem> Filtered(string query, ClipFilter filter) =>
        Ordered().Where(i => filter.Accepts(i) && i.Matches(query)).ToList();

    public List<string> AllTags => _items.SelectMany(i => i.Tags).Distinct().OrderBy(t => t, StringComparer.OrdinalIgnoreCase).ToList();
    public ClipItem? Item(Guid id) => _items.FirstOrDefault(i => i.Id == id);
    public long ImageBytes => _items.Sum(i => (long)(i.ImageBytes ?? 0));

    /// Inserts a freshly captured item; duplicates (same hash) move to the top instead.
    public void Insert(ClipItem item)
    {
        var idx = _items.FindIndex(i => i.Hash == item.Hash);
        if (idx >= 0)
        {
            var existing = _items[idx];
            _items.RemoveAt(idx);
            existing.CopiedAt = DateTime.UtcNow;
            existing.SourceBundleId = item.SourceBundleId ?? existing.SourceBundleId;
            existing.SourceAppName = item.SourceAppName ?? existing.SourceAppName;
            if (item.IsSensitive) { existing.IsSensitive = true; existing.ExpiresAt = item.ExpiresAt; }
            if (item.ImageFile != null && item.ImageFile != existing.ImageFile) ImageStore.Delete(item.ImageFile);
            _items.Insert(0, existing);
        }
        else
        {
            _items.Insert(0, item);
        }
        Trim();
        OnChanged();
    }

    public void MarkUsed(Guid id)
    {
        var idx = _items.FindIndex(i => i.Id == id);
        if (idx < 0) return;
        var item = _items[idx];
        _items.RemoveAt(idx);
        item.CopiedAt = DateTime.UtcNow;
        item.UseCount++;
        _items.Insert(0, item);
        OnChanged();
    }

    public void Update(Guid id, Action<ClipItem> mutate)
    {
        var item = Item(id);
        if (item == null) return;
        mutate(item);
        OnChanged();
    }

    public void TogglePin(Guid id) => Update(id, i =>
    {
        i.IsPinned = !i.IsPinned;
        i.PinnedAt = i.IsPinned ? DateTime.UtcNow : null;
        if (i.IsPinned) i.ExpiresAt = null;
    });

    public void SetTags(Guid id, IEnumerable<string> tags) => Update(id, i =>
        i.Tags = tags.Select(t => t.Trim().TrimStart('#').ToLowerInvariant()).Where(t => t.Length > 0).Distinct().ToList());

    public void Delete(IEnumerable<Guid> ids)
    {
        var set = ids.ToHashSet();
        foreach (var i in _items.Where(i => set.Contains(i.Id) && i.ImageFile != null)) ImageStore.Delete(i.ImageFile!);
        _items.RemoveAll(i => set.Contains(i.Id));
        OnChanged();
    }

    public void Clear(bool keepPinned = true) => Delete(_items.Where(i => !keepPinned || !i.IsPinned).Select(i => i.Id).ToList());

    private void Trim()
    {
        var limit = Math.Max(1, LimitProvider());
        var unpinned = _items.Where(i => !i.IsPinned).OrderByDescending(i => i.CopiedAt).ToList();
        if (unpinned.Count <= limit) return;
        var drop = unpinned.Skip(limit).Select(i => i.Id).ToHashSet();
        foreach (var i in _items.Where(i => drop.Contains(i.Id) && i.ImageFile != null)) ImageStore.Delete(i.ImageFile!);
        _items.RemoveAll(i => drop.Contains(i.Id));
    }

    public void ApplyLimit()
    {
        var before = _items.Count;
        Trim();
        if (_items.Count != before) OnChanged();
    }

    private void RemoveExpired()
    {
        var now = DateTime.UtcNow;
        var expired = _items.Where(i => !i.IsPinned && i.ExpiresAt is DateTime e && e <= now).Select(i => i.Id).ToList();
        if (expired.Count > 0) Delete(expired);
    }

    public void Import(IEnumerable<ClipItem> incoming, bool replace)
    {
        if (replace)
        {
            foreach (var i in _items.Where(i => i.ImageFile != null)) ImageStore.Delete(i.ImageFile!);
            _items.Clear();
            _items.AddRange(incoming);
        }
        else
        {
            var known = _items.Select(i => i.Hash).ToHashSet();
            _items.AddRange(incoming.Where(i => !known.Contains(i.Hash)));
            _items.Sort((a, b) => b.CopiedAt.CompareTo(a.CopiedAt));
        }
        Trim();
        OnChanged();
    }
}

/// PNG files + thumbnails in %APPDATA%\Copia\Images (same naming as the Mac app).
public static class ImageStore
{
    private static readonly Dictionary<string, BitmapSource> Cache = new();

    public static string PathOf(string name) => System.IO.Path.Combine(AppPaths.Images, name);
    public static string ThumbPathOf(string name) => System.IO.Path.Combine(AppPaths.Images, "thumb_" + name);

    /// Saves a captured bitmap. Returns (fileName, width, height, bytes, pngData) or null.
    public static (string Name, int Width, int Height, int Bytes, byte[] Png)? Save(BitmapSource image, Guid id)
    {
        try
        {
            var name = id.ToString("D").ToUpperInvariant() + ".png";
            var png = EncodePng(image);
            Json.WriteBytes(PathOf(name), png);
            var scale = Math.Min(1.0, 220.0 / Math.Max(image.PixelWidth, image.PixelHeight));
            if (scale < 1)
            {
                var thumb = new TransformedBitmap(image, new System.Windows.Media.ScaleTransform(scale, scale));
                Json.WriteBytes(ThumbPathOf(name), EncodePng(thumb));
            }
            return (name, image.PixelWidth, image.PixelHeight, png.Length, png);
        }
        catch { return null; }
    }

    public static byte[] EncodePng(BitmapSource image)
    {
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(image));
        using var ms = new MemoryStream();
        enc.Save(ms);
        return ms.ToArray();
    }

    public static BitmapSource? Load(string name, bool thumbnail = false)
    {
        var key = (thumbnail ? "t_" : "") + name;
        if (Cache.TryGetValue(key, out var hit)) return hit;
        var path = thumbnail && File.Exists(ThumbPathOf(name)) ? ThumbPathOf(name) : PathOf(name);
        if (!File.Exists(path)) return null;
        try
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.UriSource = new Uri(path);
            bmp.EndInit();
            bmp.Freeze();
            if (Cache.Count > 300) Cache.Clear();
            Cache[key] = bmp;
            return bmp;
        }
        catch { return null; }
    }

    public static byte[]? Data(string name) => File.Exists(PathOf(name)) ? File.ReadAllBytes(PathOf(name)) : null;

    public static void Delete(string name)
    {
        Cache.Remove(name); Cache.Remove("t_" + name);
        try { File.Delete(PathOf(name)); } catch { }
        try { File.Delete(ThumbPathOf(name)); } catch { }
    }

    public static void Sweep(HashSet<string> keep)
    {
        try
        {
            foreach (var f in Directory.GetFiles(AppPaths.Images))
            {
                var n = System.IO.Path.GetFileName(f);
                var b = n.StartsWith("thumb_") ? n[6..] : n;
                if (!keep.Contains(b)) File.Delete(f);
            }
        }
        catch { }
    }
}
