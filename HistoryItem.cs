using System;

namespace CronoCopy;

public enum HistoryItemKind
{
    Text = 0,
    Image = 1
}

public sealed class HistoryItem
{
    public HistoryItemKind Kind { get; set; } = HistoryItemKind.Text;
    public string Text { get; set; } = string.Empty;
    public DateTime CopiedAtUtc { get; set; } = DateTime.UtcNow;
    public bool IsPinned { get; set; }
    public DateTime? PinnedAtUtc { get; set; }

    // Populated only when Kind == HistoryItemKind.Image
    public string? ImageFileName { get; set; }
    public string? ImageHash { get; set; }
    public int ImageWidth { get; set; }
    public int ImageHeight { get; set; }
    public long ImageByteSize { get; set; }

    public bool IsImage => Kind == HistoryItemKind.Image && !string.IsNullOrWhiteSpace(ImageFileName);

    public bool MatchesIdentity(HistoryItem other)
    {
        if (Kind != other.Kind)
            return false;

        if (Kind == HistoryItemKind.Image)
        {
            if (!string.IsNullOrEmpty(ImageHash) && !string.IsNullOrEmpty(other.ImageHash))
                return string.Equals(ImageHash, other.ImageHash, StringComparison.OrdinalIgnoreCase);

            return string.Equals(ImageFileName, other.ImageFileName, StringComparison.OrdinalIgnoreCase);
        }

        return string.Equals(Text, other.Text, StringComparison.Ordinal);
    }

    public HistoryItem Clone()
    {
        return new HistoryItem
        {
            Kind = Kind,
            Text = Text,
            CopiedAtUtc = CopiedAtUtc,
            IsPinned = IsPinned,
            PinnedAtUtc = PinnedAtUtc,
            ImageFileName = ImageFileName,
            ImageHash = ImageHash,
            ImageWidth = ImageWidth,
            ImageHeight = ImageHeight,
            ImageByteSize = ImageByteSize
        };
    }
}

public enum AppThemeMode
{
    System = 0,
    Dark = 1,
    Light = 2
}

public sealed class AppSettings
{
    public AppThemeMode Theme { get; set; } = AppThemeMode.System;
}
