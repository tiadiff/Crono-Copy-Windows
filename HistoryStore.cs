using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;

namespace CronoCopy;

public sealed class HistoryStore
{
    public const int MaxItems = 200;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    private readonly object _sync = new();
    private readonly string _storageDir;
    private readonly string _imagesDir;
    private readonly string _historyPath;
    private readonly string _settingsPath;
    private readonly List<HistoryItem> _items = new();

    public AppSettings Settings { get; private set; } = new();

    public event EventHandler? Changed;

    public HistoryStore(string? storageDirOverride = null)
    {
        _storageDir = string.IsNullOrWhiteSpace(storageDirOverride)
            ? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "CronoCopy")
            : storageDirOverride;
        _imagesDir = Path.Combine(_storageDir, "images");
        _historyPath = Path.Combine(_storageDir, "history.json");
        _settingsPath = Path.Combine(_storageDir, "settings.json");

        Load();
    }

    public string StorageDirectory => _storageDir;
    public string ImagesDirectory => _imagesDir;

    public string? GetImagePath(HistoryItem item)
    {
        if (!item.IsImage || string.IsNullOrWhiteSpace(item.ImageFileName))
            return null;

        string safeName = Path.GetFileName(item.ImageFileName);
        if (string.IsNullOrWhiteSpace(safeName))
            return null;

        return Path.Combine(_imagesDir, safeName);
    }

    public static string ComputeImageHash(byte[] pngBytes)
    {
        byte[] hash = SHA256.HashData(pngBytes);
        return Convert.ToHexString(hash.AsSpan(0, 12)).ToLowerInvariant();
    }

    public IReadOnlyList<HistoryItem> GetSnapshot()
    {
        lock (_sync)
        {
            return _items.Select(i => i.Clone()).ToList();
        }
    }

    public int Count
    {
        get
        {
            lock (_sync)
            {
                return _items.Count;
            }
        }
    }

    public int PinnedCount
    {
        get
        {
            lock (_sync)
            {
                return _items.Count(i => i.IsPinned);
            }
        }
    }

    public int UnpinnedCount
    {
        get
        {
            lock (_sync)
            {
                return _items.Count(i => !i.IsPinned);
            }
        }
    }

    public void Load()
    {
        lock (_sync)
        {
            Settings = TryReadJson<AppSettings>(_settingsPath) ?? new AppSettings();

            var loadedItems = TryReadJson<List<HistoryItem>>(_historyPath)
                              ?? TryReadJson<List<HistoryItem>>(_historyPath + ".bak");

            _items.Clear();
            if (loadedItems != null)
            {
                var pinned = new List<HistoryItem>();
                var unpinned = new List<HistoryItem>();
                var seenText = new HashSet<string>(StringComparer.Ordinal);
                var seenImages = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                foreach (var item in loadedItems)
                {
                    if (item == null)
                        continue;

                    if (item.Kind == HistoryItemKind.Image)
                    {
                        string? safeFile = string.IsNullOrWhiteSpace(item.ImageFileName)
                            ? null
                            : Path.GetFileName(item.ImageFileName);
                        if (string.IsNullOrWhiteSpace(safeFile))
                            continue;

                        string fullPath = Path.Combine(_imagesDir, safeFile);
                        if (!File.Exists(fullPath))
                            continue;

                        string imgKey = !string.IsNullOrWhiteSpace(item.ImageHash)
                            ? item.ImageHash
                            : Path.GetFileNameWithoutExtension(safeFile);
                        if (!seenImages.Add(imgKey))
                            continue;

                        long fileSize = item.ImageByteSize > 0
                            ? item.ImageByteSize
                            : new FileInfo(fullPath).Length;

                        var normalizedImg = new HistoryItem
                        {
                            Kind = HistoryItemKind.Image,
                            Text = string.IsNullOrWhiteSpace(item.Text)
                                ? BuildImageLabel(item.ImageWidth, item.ImageHeight)
                                : item.Text,
                            CopiedAtUtc = item.CopiedAtUtc == default ? DateTime.UtcNow : item.CopiedAtUtc,
                            IsPinned = item.IsPinned,
                            PinnedAtUtc = item.IsPinned ? (item.PinnedAtUtc ?? item.CopiedAtUtc) : null,
                            ImageFileName = safeFile,
                            ImageHash = imgKey,
                            ImageWidth = item.ImageWidth,
                            ImageHeight = item.ImageHeight,
                            ImageByteSize = fileSize
                        };

                        if (normalizedImg.IsPinned)
                            pinned.Add(normalizedImg);
                        else
                            unpinned.Add(normalizedImg);
                    }
                    else
                    {
                        if (string.IsNullOrWhiteSpace(item.Text))
                            continue;

                        if (!seenText.Add(item.Text))
                            continue;

                        var normalized = new HistoryItem
                        {
                            Kind = HistoryItemKind.Text,
                            Text = item.Text,
                            CopiedAtUtc = item.CopiedAtUtc == default ? DateTime.UtcNow : item.CopiedAtUtc,
                            IsPinned = item.IsPinned,
                            PinnedAtUtc = item.IsPinned ? (item.PinnedAtUtc ?? item.CopiedAtUtc) : null
                        };

                        if (normalized.IsPinned)
                            pinned.Add(normalized);
                        else
                            unpinned.Add(normalized);
                    }
                }

                // Pinned items always come first; never drop pinned items
                _items.AddRange(pinned);
                int remainingSlots = Math.Max(0, MaxItems - _items.Count);
                _items.AddRange(unpinned.Take(remainingSlots));
            }

            CleanupOrphanImagesLocked();
        }
    }

    public void AddOrPromote(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return;

        lock (_sync)
        {
            int existingIdx = _items.FindIndex(i =>
                i.Kind == HistoryItemKind.Text &&
                string.Equals(i.Text, text, StringComparison.Ordinal));

            if (existingIdx >= 0 && _items[existingIdx].IsPinned)
            {
                _items[existingIdx].CopiedAtUtc = DateTime.UtcNow;
                SaveHistoryLocked();
            }
            else
            {
                if (existingIdx >= 0)
                {
                    _items.RemoveAt(existingIdx);
                }

                int firstUnpinnedIdx = _items.FindIndex(i => !i.IsPinned);
                int insertIdx = firstUnpinnedIdx >= 0 ? firstUnpinnedIdx : _items.Count;

                _items.Insert(insertIdx, new HistoryItem
                {
                    Kind = HistoryItemKind.Text,
                    Text = text,
                    CopiedAtUtc = DateTime.UtcNow,
                    IsPinned = false
                });

                TrimUnpinnedExcessLocked();
                SaveHistoryLocked();
                CleanupOrphanImagesLocked();
            }
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    public string? AddOrPromoteImage(byte[] pngBytes, int width, int height)
    {
        if (pngBytes == null || pngBytes.Length == 0 || width <= 0 || height <= 0)
            return null;

        string hash = ComputeImageHash(pngBytes);
        string fileName = $"{hash}.png";

        lock (_sync)
        {
            try
            {
                Directory.CreateDirectory(_imagesDir);
                string targetPath = Path.Combine(_imagesDir, fileName);
                if (!File.Exists(targetPath))
                {
                    string tempPath = targetPath + ".tmp";
                    File.WriteAllBytes(tempPath, pngBytes);
                    File.Move(tempPath, targetPath, overwrite: true);
                }
            }
            catch
            {
                return null;
            }

            int existingIdx = _items.FindIndex(i =>
                i.Kind == HistoryItemKind.Image &&
                string.Equals(i.ImageHash, hash, StringComparison.OrdinalIgnoreCase));

            if (existingIdx >= 0 && _items[existingIdx].IsPinned)
            {
                _items[existingIdx].CopiedAtUtc = DateTime.UtcNow;
                SaveHistoryLocked();
            }
            else
            {
                if (existingIdx >= 0)
                {
                    _items.RemoveAt(existingIdx);
                }

                int firstUnpinnedIdx = _items.FindIndex(i => !i.IsPinned);
                int insertIdx = firstUnpinnedIdx >= 0 ? firstUnpinnedIdx : _items.Count;

                _items.Insert(insertIdx, new HistoryItem
                {
                    Kind = HistoryItemKind.Image,
                    Text = BuildImageLabel(width, height),
                    CopiedAtUtc = DateTime.UtcNow,
                    IsPinned = false,
                    ImageFileName = fileName,
                    ImageHash = hash,
                    ImageWidth = width,
                    ImageHeight = height,
                    ImageByteSize = pngBytes.Length
                });

                TrimUnpinnedExcessLocked();
                SaveHistoryLocked();
                CleanupOrphanImagesLocked();
            }
        }

        Changed?.Invoke(this, EventArgs.Empty);
        return hash;
    }

    public void PromoteExistingImage(HistoryItem target)
    {
        if (!target.IsImage)
            return;

        bool changed = false;
        lock (_sync)
        {
            int idx = _items.FindIndex(i => i.MatchesIdentity(target));
            if (idx >= 0)
            {
                HistoryItem existing = _items[idx];
                existing.CopiedAtUtc = DateTime.UtcNow;
                if (!existing.IsPinned)
                {
                    _items.RemoveAt(idx);
                    int firstUnpinnedIdx = _items.FindIndex(i => !i.IsPinned);
                    int insertIdx = firstUnpinnedIdx >= 0 ? firstUnpinnedIdx : _items.Count;
                    _items.Insert(insertIdx, existing);
                }
                SaveHistoryLocked();
                changed = true;
            }
        }

        if (changed)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    public bool TogglePin(HistoryItem target)
    {
        bool newPinState = false;
        bool changed = false;

        lock (_sync)
        {
            int idx = _items.FindIndex(i => i.MatchesIdentity(target));
            if (idx >= 0)
            {
                HistoryItem item = _items[idx];
                _items.RemoveAt(idx);

                newPinState = !item.IsPinned;
                item.IsPinned = newPinState;
                item.PinnedAtUtc = newPinState ? DateTime.UtcNow : null;

                int firstUnpinnedIdx = _items.FindIndex(i => !i.IsPinned);
                int insertIdx = firstUnpinnedIdx >= 0 ? firstUnpinnedIdx : _items.Count;
                _items.Insert(insertIdx, item);

                if (!newPinState)
                {
                    TrimUnpinnedExcessLocked();
                }

                SaveHistoryLocked();
                CleanupOrphanImagesLocked();
                changed = true;
            }
        }

        if (changed)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }

        return newPinState;
    }

    public bool RemoveItem(HistoryItem target)
    {
        bool removed;
        lock (_sync)
        {
            removed = _items.RemoveAll(i => i.MatchesIdentity(target)) > 0;
            if (removed)
            {
                SaveHistoryLocked();
                CleanupOrphanImagesLocked();
            }
        }

        if (removed)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }

        return removed;
    }

    /// <summary>
    /// Clears unpinned history items while keeping pinned items intact permanently,
    /// unless includePinned is explicitly set to true.
    /// </summary>
    public void Clear(bool includePinned = false)
    {
        lock (_sync)
        {
            if (includePinned)
            {
                _items.Clear();
            }
            else
            {
                _items.RemoveAll(i => !i.IsPinned);
            }
            SaveHistoryLocked();
            CleanupOrphanImagesLocked();
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void SetTheme(AppThemeMode theme)
    {
        lock (_sync)
        {
            Settings.Theme = theme;
            WriteAtomicJson(_settingsPath, Settings);
        }
    }

    public void Flush()
    {
        lock (_sync)
        {
            SaveHistoryLocked();
            WriteAtomicJson(_settingsPath, Settings);
        }
    }

    private static string BuildImageLabel(int width, int height)
    {
        return width > 0 && height > 0
            ? $"Image  {width} × {height}"
            : "Image";
    }

    private void TrimUnpinnedExcessLocked()
    {
        while (_items.Count > MaxItems)
        {
            int lastUnpinnedIdx = _items.FindLastIndex(i => !i.IsPinned);
            if (lastUnpinnedIdx < 0)
                break;

            _items.RemoveAt(lastUnpinnedIdx);
        }
    }

    private void CleanupOrphanImagesLocked()
    {
        try
        {
            if (!Directory.Exists(_imagesDir))
                return;

            var activeFiles = new HashSet<string>(
                _items
                    .Where(i => i.IsImage && !string.IsNullOrWhiteSpace(i.ImageFileName))
                    .Select(i => Path.GetFileName(i.ImageFileName!)),
                StringComparer.OrdinalIgnoreCase);

            foreach (string file in Directory.EnumerateFiles(_imagesDir, "*.png"))
            {
                string name = Path.GetFileName(file);
                if (!activeFiles.Contains(name))
                {
                    try
                    {
                        File.Delete(file);
                    }
                    catch
                    {
                        // Ignore transient file locks
                    }
                }
            }
        }
        catch
        {
            // Ignore filesystem cleanup errors
        }
    }

    private void SaveHistoryLocked()
    {
        WriteAtomicJson(_historyPath, _items, keepBackup: true);
    }

    private static T? TryReadJson<T>(string path) where T : class
    {
        try
        {
            if (!File.Exists(path))
                return null;

            string json = File.ReadAllText(path);
            if (string.IsNullOrWhiteSpace(json))
                return null;

            return JsonSerializer.Deserialize<T>(json, JsonOptions);
        }
        catch
        {
            return null;
        }
    }

    private void WriteAtomicJson<T>(string targetPath, T payload, bool keepBackup = false)
    {
        try
        {
            Directory.CreateDirectory(_storageDir);
            string json = JsonSerializer.Serialize(payload, JsonOptions);
            string tempPath = targetPath + ".tmp";

            for (int attempt = 0; attempt < 3; attempt++)
            {
                try
                {
                    File.WriteAllText(tempPath, json);
                    if (keepBackup && File.Exists(targetPath))
                    {
                        File.Copy(targetPath, targetPath + ".bak", overwrite: true);
                    }
                    File.Move(tempPath, targetPath, overwrite: true);
                    break;
                }
                catch (IOException) when (attempt < 2)
                {
                    Thread.Sleep(25);
                }
            }
        }
        catch
        {
            // Ignore transient disk write failures
        }
    }
}
