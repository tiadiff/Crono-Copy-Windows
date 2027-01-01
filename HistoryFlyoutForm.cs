using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace CronoCopy;

public sealed class HistoryFlyoutForm : Form
{
    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
    private static extern int SetWindowTheme(IntPtr hwnd, string? pszSubAppName, string? pszSubIdList);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, string lParam);

    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    private const int DWMWA_BORDER_COLOR = 34;
    private const int DWMWCP_ROUND = 2;
    private const int EM_SETCUEBANNER = 0x1501;

    private const int PreviewMaxChars = 50_000;
    private const int JsonDetectMaxChars = 200_000;

    private readonly HistoryStore _store;
    private readonly Action<HistoryItem> _onSelectItem;

    private readonly BufferedSurface _surface;
    private readonly TextBox _searchBox;
    private readonly RichTextBox _previewBox;
    private readonly ToolTip _toolTip;
    private readonly System.Windows.Forms.Timer _statusTimer;

    private ThemePalette _palette;
    private Screen _currentScreen;
    private bool _hasNativeDwmBorder;
    private bool _isUpdatingBounds;
    private bool _suppressAutoClose;

    private List<HistoryItem> _allItems = new();
    private List<DisplayEntry> _filteredItems = new();
    private readonly List<ListVisualRow> _visualRows = new();
    private string _activeSearchQuery = string.Empty;

    // Detached thumbnail cache & active full-resolution image preview (zero disk locks)
    private readonly Dictionary<string, Bitmap> _thumbCache = new(StringComparer.OrdinalIgnoreCase);
    private Bitmap? _previewImage;
    private string? _previewCachedImageFile;

    // Selection, hover, and anti-conflict state
    private int _selectedIndex = -1;
    private int _hoveredIndex = -1;
    private bool _hoveredOnPin;
    private bool _hoveredOnDelete;
    private HitTarget _hoveredTarget = HitTarget.None;
    private Point _lastMousePoint = new(int.MinValue, int.MinValue);
    private bool _suppressHoverUntilMouseMove;

    // Custom scrollbar state
    private int _scrollOffset;
    private int _listContentHeight;
    private bool _hoveredScrollbar;
    private bool _isDraggingScrollbar;
    private int _scrollDragStartY;
    private int _scrollDragStartOffset;

    // Text preview state & anti-flicker cache
    private string? _previewCachedSourceText;
    private string? _previewPrettyJson;
    private bool _previewPrettyActive;
    private bool? _previewMonoOverride;
    private bool _previewWordWrap = true;
    private bool _previewIsTruncated;

    // Transient inline footer micro-feedback
    private string? _transientStatus;
    private string _lastToolTipText = string.Empty;

    // Layout geometry
    private Rectangle _headerRect;
    private Rectangle _searchIconRect;
    private Rectangle _searchClearRect;
    private Rectangle _countRect;
    private Rectangle _headerDividerRect;
    private Rectangle _btnThemeRect;
    private Rectangle _btnClearRect;
    private Rectangle _btnCloseRect;

    private int _splitX;
    private Rectangle _listViewportRect;
    private Rectangle _scrollTrackRect;
    private Rectangle _scrollThumbRect;

    private Rectangle _previewPaneRect;
    private Rectangle _previewMetaRect;
    private Rectangle _previewColorBannerRect;
    private Rectangle _previewBodyRect;
    private Rectangle _previewTruncateNoteRect;
    private Rectangle _btnJsonRect;
    private Rectangle _btnMonoRect;
    private Rectangle _btnWrapRect;
    private Rectangle _btnSaveImageRect;

    private Rectangle _footerRect;
    private Rectangle _footerStatusRect;
    private Rectangle _btnPreviewPinRect;
    private Rectangle _btnPreviewExpandRect;
    private Rectangle _btnPreviewCopyRect;

    // Fonts (DPI-aware)
    private Font _searchFont = null!;
    private Font _sectionFont = null!;
    private Font _rowFont = null!;
    private Font _rowMatchFont = null!;
    private Font _ageFont = null!;
    private Font _metaFont = null!;
    private Font _tagFont = null!;
    private Font _footerFont = null!;
    private Font _buttonFont = null!;
    private Font _previewSansFont = null!;
    private Font _previewMonoFont = null!;
    private Font _emptyTitleFont = null!;
    private Font _colorHexFont = null!;

    public long LastAutoHideTick { get; private set; }

    private enum ContentKind
    {
        Text,
        MultiLine,
        Url,
        Email,
        Path,
        Command,
        Sql,
        Json,
        Markup,
        Code,
        KeyId,
        Network,
        Color,
        Image
    }

    private enum ListRowKind
    {
        SectionHeader,
        Divider,
        Entry
    }

    private enum HitTarget
    {
        None,
        SearchClear,
        Theme,
        ClearAll,
        Close,
        PreviewJson,
        PreviewMono,
        PreviewWrap,
        PreviewSaveImage,
        PreviewPin,
        PreviewExpand,
        PreviewCopy,
        Scrollbar
    }

    private sealed class DisplayEntry
    {
        public required HistoryItem Item { get; init; }
        public required int OriginalRank { get; init; }
        public required ContentKind Kind { get; init; }
        public required string RowTitle { get; init; }
        public required string SearchDisplayTitle { get; init; }
        public required int LineCount { get; init; }
        public required bool PreferMonospace { get; init; }
        public string? CustomTypeTag { get; init; }
        public Color? HexColor { get; init; }
        public string? NormalizedHex { get; init; }

        public string TypeTag => CustomTypeTag ?? Kind switch
        {
            ContentKind.Image => "IMAGE",
            ContentKind.Color => "COLOR",
            ContentKind.Url => "URL",
            ContentKind.Email => "EMAIL",
            ContentKind.Path => "PATH",
            ContentKind.Command => "CMD",
            ContentKind.Sql => "SQL",
            ContentKind.Json => "JSON",
            ContentKind.Markup => "HTML",
            ContentKind.Code => "CODE",
            ContentKind.KeyId => "KEY",
            ContentKind.Network => "NET",
            ContentKind.MultiLine => "NOTES",
            _ => "TEXT"
        };
    }

    private readonly struct ListVisualRow
    {
        public ListRowKind Kind { get; init; }
        public int EntryIndex { get; init; }
        public string? Label { get; init; }
        public int Y { get; init; }
        public int Height { get; init; }
    }

    private sealed class BufferedSurface : Control
    {
        public BufferedSurface()
        {
            SetStyle(
                ControlStyles.AllPaintingInWmPaint |
                ControlStyles.UserPaint |
                ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.ResizeRedraw,
                true);
            TabStop = false;
        }
    }

    public HistoryFlyoutForm(HistoryStore store, Action<HistoryItem> onSelectItem)
    {
        _store = store;
        _onSelectItem = onSelectItem;
        _palette = ThemePalette.Resolve(_store.Settings.Theme);
        _currentScreen = Screen.PrimaryScreen ?? Screen.AllScreens[0];

        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        KeyPreview = true;
        AutoScaleMode = AutoScaleMode.Dpi;
        Text = "Crono-Copy";

        try
        {
            string iconPath = Path.Combine(AppContext.BaseDirectory, "icon.ico");
            if (File.Exists(iconPath))
            {
                Icon = new Icon(iconPath);
            }
        }
        catch
        {
            // Ignore missing icon fallback
        }

        RebuildFonts();

        _toolTip = new ToolTip
        {
            InitialDelay = 420,
            ReshowDelay = 120,
            AutoPopDelay = 3000,
            ShowAlways = true
        };

        _surface = new BufferedSurface { Dock = DockStyle.Fill };
        _surface.Paint += Surface_Paint;
        _surface.MouseMove += Surface_MouseMove;
        _surface.MouseLeave += Surface_MouseLeave;
        _surface.MouseDown += Surface_MouseDown;
        _surface.MouseUp += Surface_MouseUp;
        _surface.MouseWheel += Surface_MouseWheel;

        _statusTimer = new System.Windows.Forms.Timer { Interval = 1800 };
        _statusTimer.Tick += (_, _) =>
        {
            _statusTimer.Stop();
            _transientStatus = null;
            if (!IsDisposed && IsHandleCreated)
            {
                _surface.Invalidate(_footerRect);
            }
        };

        _searchBox = new TextBox
        {
            BorderStyle = BorderStyle.None
        };
        _searchBox.HandleCreated += (_, _) => ApplySearchCueBanner();
        _searchBox.TextChanged += (_, _) => ApplyFilter(resetScroll: true);
        _searchBox.GotFocus += (_, _) => _surface.Invalidate(_headerRect);
        _searchBox.LostFocus += (_, _) => _surface.Invalidate(_headerRect);

        _previewBox = new RichTextBox
        {
            BorderStyle = BorderStyle.None,
            ReadOnly = true,
            Multiline = true,
            WordWrap = _previewWordWrap,
            DetectUrls = false,
            ShortcutsEnabled = true,
            ScrollBars = RichTextBoxScrollBars.Vertical,
            TabStop = false
        };
        _previewBox.HandleCreated += (_, _) => ApplyPreviewScrollbarTheme();

        _surface.Controls.Add(_searchBox);
        _surface.Controls.Add(_previewBox);
        Controls.Add(_surface);

        ApplyThemeColors();
        _store.Changed += Store_Changed;
    }

    protected override CreateParams CreateParams
    {
        get
        {
            const int CS_DROPSHADOW = 0x00020000;
            CreateParams cp = base.CreateParams;
            cp.ClassStyle |= CS_DROPSHADOW;
            return cp;
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        ApplyDwmAttributes();
        ApplyPreviewScrollbarTheme();
        ApplySearchCueBanner();
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        RebuildFonts();
        ClearThumbCache();
        UpdateWindowBounds();
        RebuildVisualRows();
        SyncPreviewContent(forceRefresh: true);
        _surface.Invalidate();
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (!_isUpdatingBounds)
        {
            RecalculateLayout();
        }
    }

    protected override void OnDeactivate(EventArgs e)
    {
        base.OnDeactivate(e);
        if (_suppressAutoClose)
            return;

        if (Visible)
        {
            LastAutoHideTick = Environment.TickCount64;
            HideAndReleasePreviewImage();
        }
    }

    public void ShowFlyout()
    {
        _currentScreen = Screen.FromPoint(Cursor.Position);
        _palette = ThemePalette.Resolve(_store.Settings.Theme);
        ApplyThemeColors();
        ApplyDwmAttributes();
        ApplyPreviewScrollbarTheme();

        _transientStatus = null;
        _statusTimer.Stop();
        _hoveredIndex = -1;
        _hoveredTarget = HitTarget.None;
        _suppressHoverUntilMouseMove = true;
        _lastMousePoint = new Point(int.MinValue, int.MinValue);

        UpdateWindowBounds();
        ReloadData(resetSearch: true);

        Show();
        Activate();
        BringToFront();
        _searchBox.Focus();
        _searchBox.SelectAll();
    }

    public void RefreshTheme()
    {
        _palette = ThemePalette.Resolve(_store.Settings.Theme);
        ApplyThemeColors();
        ApplyDwmAttributes();
        ApplyPreviewScrollbarTheme();
        _surface.Invalidate();
    }

    private void HideAndReleasePreviewImage()
    {
        Hide();
        ReleasePreviewImage();
    }

    private void ReleasePreviewImage()
    {
        _previewImage?.Dispose();
        _previewImage = null;
        _previewCachedImageFile = null;
    }

    private void Store_Changed(object? sender, EventArgs e)
    {
        if (IsDisposed || !IsHandleCreated)
            return;

        if (InvokeRequired)
        {
            BeginInvoke((MethodInvoker)(() => ReloadData(resetSearch: false)));
        }
        else
        {
            ReloadData(resetSearch: false);
        }
    }

    private void ReloadData(bool resetSearch)
    {
        IReadOnlyList<HistoryItem> snapshot = _store.GetSnapshot();
        _allItems = new List<HistoryItem>(snapshot.Count);
        for (int i = 0; i < snapshot.Count; i++)
        {
            _allItems.Add(snapshot[i]);
        }

        PruneThumbCache();

        if (resetSearch && _searchBox.TextLength > 0)
        {
            _searchBox.Text = string.Empty;
            return;
        }

        ApplyFilter(resetScroll: resetSearch);
    }

    private void ApplyFilter(bool resetScroll)
    {
        HistoryItem? prevSelected = (_selectedIndex >= 0 && _selectedIndex < _filteredItems.Count)
            ? _filteredItems[_selectedIndex].Item
            : null;

        string query = _searchBox.Text.Trim();
        _activeSearchQuery = query;

        var next = new List<DisplayEntry>(_allItems.Count);
        for (int i = 0; i < _allItems.Count; i++)
        {
            HistoryItem item = _allItems[i];
            if (query.Length > 0 && !MatchesSearchQuery(item, query))
            {
                continue;
            }

            next.Add(BuildDisplayEntry(item, i + 1, query));
        }

        _filteredItems = next;
        _hoveredIndex = -1;
        _hoveredOnPin = false;
        _hoveredOnDelete = false;

        if (_filteredItems.Count == 0)
        {
            _selectedIndex = -1;
            _scrollOffset = 0;
        }
        else if (resetScroll)
        {
            _selectedIndex = 0;
            _scrollOffset = 0;
        }
        else
        {
            int preservedIdx = prevSelected != null
                ? _filteredItems.FindIndex(e => e.Item.MatchesIdentity(prevSelected))
                : -1;

            if (preservedIdx >= 0)
            {
                _selectedIndex = preservedIdx;
            }
            else
            {
                _selectedIndex = Math.Clamp(_selectedIndex, 0, _filteredItems.Count - 1);
            }
        }

        RebuildVisualRows();
        SyncPreviewContent(forceRefresh: false);
        RecalculateLayout();
        _surface.Invalidate();
    }

    private static bool MatchesSearchQuery(HistoryItem item, string query)
    {
        if (item.IsImage)
        {
            string searchable = $"image photo screenshot screen img png picture foto immagine cattura {item.ImageWidth}x{item.ImageHeight} {item.ImageWidth}×{item.ImageHeight}";
            return searchable.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        return item.Text.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0;
    }

    private void UpdateWindowBounds()
    {
        Rectangle work = _currentScreen.WorkingArea;
        Rectangle screenBounds = _currentScreen.Bounds;

        int targetW = Math.Min(Scale(820), Math.Max(Scale(560), work.Width - Scale(32)));
        int targetH = Math.Min(Scale(540), Math.Max(Scale(380), work.Height - Scale(32)));

        int edgeMargin = Scale(12);
        bool taskbarAtTop = work.Top > screenBounds.Top;
        bool taskbarAtLeft = work.Left > screenBounds.Left && work.Right == screenBounds.Right;

        int posX = taskbarAtLeft
            ? work.Left + edgeMargin
            : Math.Max(work.Left + edgeMargin, work.Right - targetW - edgeMargin);

        int posY = taskbarAtTop
            ? work.Top + edgeMargin
            : Math.Max(work.Top + edgeMargin, work.Bottom - targetH - edgeMargin);

        _isUpdatingBounds = true;
        try
        {
            Bounds = new Rectangle(posX, posY, targetW, targetH);
        }
        finally
        {
            _isUpdatingBounds = false;
        }

        RecalculateLayout();
    }

    private void RecalculateLayout()
    {
        int w = ClientSize.Width;
        int h = ClientSize.Height;
        if (w <= 0 || h <= 0)
            return;

        int headerH = Scale(50);
        int footerH = Scale(40);

        _headerRect = new Rectangle(0, 0, w, headerH);
        _footerRect = new Rectangle(0, h - footerH, w, footerH);

        // Header controls (right-to-left)
        int iconBtnSize = Scale(30);
        int iconBtnY = (headerH - iconBtnSize) / 2;
        int iconGap = Scale(4);
        int rightMargin = Scale(10);

        _btnCloseRect = new Rectangle(w - rightMargin - iconBtnSize, iconBtnY, iconBtnSize, iconBtnSize);
        _btnClearRect = new Rectangle(_btnCloseRect.Left - iconGap - iconBtnSize, iconBtnY, iconBtnSize, iconBtnSize);
        _btnThemeRect = new Rectangle(_btnClearRect.Left - iconGap - iconBtnSize, iconBtnY, iconBtnSize, iconBtnSize);

        int divH = Scale(16);
        _headerDividerRect = new Rectangle(_btnThemeRect.Left - Scale(8), (headerH - divH) / 2, 1, divH);

        int countW = Scale(64);
        _countRect = new Rectangle(_headerDividerRect.Left - Scale(8) - countW, 0, countW, headerH);

        int clearSearchSize = Scale(22);
        _searchClearRect = new Rectangle(
            _countRect.Left - Scale(6) - clearSearchSize,
            (headerH - clearSearchSize) / 2,
            clearSearchSize,
            clearSearchSize);

        int searchIconSize = Scale(18);
        _searchIconRect = new Rectangle(Scale(16), (headerH - searchIconSize) / 2, searchIconSize, searchIconSize);

        if (_searchBox != null)
        {
            _searchBox.Font = _searchFont;
            int tbH = _searchBox.PreferredHeight;
            int tbLeft = _searchIconRect.Right + Scale(10);
            int tbRight = _searchClearRect.Left - Scale(6);
            _searchBox.Bounds = new Rectangle(
                tbLeft,
                (headerH - tbH) / 2,
                Math.Max(Scale(80), tbRight - tbLeft),
                tbH);
        }

        // Main split (44% left list / 56% right live preview)
        _splitX = Math.Clamp((int)Math.Round(w * 0.44f), Scale(260), Math.Max(Scale(260), w - Scale(300)));
        int bodyTop = headerH;
        int bodyH = Math.Max(Scale(80), h - headerH - footerH);

        _listViewportRect = new Rectangle(0, bodyTop, _splitX, bodyH);
        _previewPaneRect = new Rectangle(_splitX + 1, bodyTop, Math.Max(Scale(120), w - _splitX - 1), bodyH);

        UpdateScrollbarGeometry();

        // Preview top meta/format bar
        int metaH = Scale(36);
        _previewMetaRect = new Rectangle(_previewPaneRect.Left, _previewPaneRect.Top, _previewPaneRect.Width, metaH);

        DisplayEntry? active = GetSelectedEntry();
        bool isImage = active?.Item.IsImage == true;

        int toggleH = Scale(24);
        int toggleY = _previewMetaRect.Top + (metaH - toggleH) / 2;
        int toggleGap = Scale(4);
        int previewPadR = Scale(14);

        if (isImage)
        {
            _btnSaveImageRect = new Rectangle(_previewPaneRect.Right - previewPadR - Scale(64), toggleY, Scale(64), toggleH);
            _btnWrapRect = Rectangle.Empty;
            _btnMonoRect = Rectangle.Empty;
            _btnJsonRect = Rectangle.Empty;
        }
        else
        {
            _btnSaveImageRect = Rectangle.Empty;
            _btnWrapRect = new Rectangle(_previewPaneRect.Right - previewPadR - Scale(46), toggleY, Scale(46), toggleH);
            _btnMonoRect = new Rectangle(_btnWrapRect.Left - toggleGap - Scale(46), toggleY, Scale(46), toggleH);
            _btnJsonRect = _previewPrettyJson != null
                ? new Rectangle(_btnMonoRect.Left - toggleGap - Scale(46), toggleY, Scale(46), toggleH)
                : Rectangle.Empty;
        }

        int previewContentTop = _previewMetaRect.Bottom + 1;

        if (!isImage && active is { Kind: ContentKind.Color, HexColor: not null })
        {
            int bannerH = Scale(58);
            _previewColorBannerRect = new Rectangle(
                _previewPaneRect.Left + Scale(16),
                previewContentTop + Scale(12),
                Math.Max(Scale(80), _previewPaneRect.Width - Scale(32)),
                bannerH);
            previewContentTop = _previewColorBannerRect.Bottom + Scale(4);
        }
        else
        {
            _previewColorBannerRect = Rectangle.Empty;
        }

        int truncateNoteH = (!isImage && _previewIsTruncated) ? Scale(24) : 0;
        _previewTruncateNoteRect = (!isImage && _previewIsTruncated)
            ? new Rectangle(_previewPaneRect.Left + Scale(16), _previewPaneRect.Bottom - truncateNoteH - Scale(4), _previewPaneRect.Width - Scale(32), truncateNoteH)
            : Rectangle.Empty;

        int padX = Scale(16);
        int padTop = Scale(12);
        int padBottom = Scale(12) + truncateNoteH;

        _previewBodyRect = new Rectangle(
            _previewPaneRect.Left + padX,
            previewContentTop + padTop,
            Math.Max(Scale(60), _previewPaneRect.Width - padX * 2),
            Math.Max(Scale(40), _previewPaneRect.Bottom - previewContentTop - padTop - padBottom));

        if (_previewBox != null)
        {
            bool showTextBox = active != null && !isImage;
            _previewBox.Visible = showTextBox;
            if (showTextBox)
            {
                _previewBox.Bounds = _previewBodyRect;
            }
        }

        // Unified Footer (left hints + right preview actions)
        int fBtnH = Scale(28);
        int fBtnY = _footerRect.Top + (_footerRect.Height - fBtnH) / 2;

        _footerStatusRect = new Rectangle(Scale(14), _footerRect.Top, Math.Max(Scale(80), _splitX - Scale(24)), _footerRect.Height);

        if (active != null)
        {
            int actLeft = _splitX + Scale(14);
            _btnPreviewPinRect = new Rectangle(actLeft, fBtnY, Scale(72), fBtnH);
            _btnPreviewExpandRect = new Rectangle(_btnPreviewPinRect.Right + Scale(6), fBtnY, Scale(78), fBtnH);
            _btnPreviewCopyRect = new Rectangle(w - Scale(14) - Scale(84), fBtnY, Scale(84), fBtnH);
        }
        else
        {
            _btnPreviewPinRect = Rectangle.Empty;
            _btnPreviewExpandRect = Rectangle.Empty;
            _btnPreviewCopyRect = Rectangle.Empty;
        }
    }

    private void RebuildVisualRows()
    {
        _visualRows.Clear();

        if (_filteredItems.Count == 0)
        {
            _listContentHeight = 0;
            _scrollOffset = 0;
            UpdateScrollbarGeometry();
            return;
        }

        int pinnedCount = 0;
        for (int i = 0; i < _filteredItems.Count; i++)
        {
            if (_filteredItems[i].Item.IsPinned)
                pinnedCount++;
            else
                break;
        }

        int y = Scale(8);
        int rowH = Scale(36);
        int rowGap = Scale(2);
        int sectionH = Scale(24);
        int dividerH = Scale(13);

        if (pinnedCount > 0)
        {
            _visualRows.Add(new ListVisualRow
            {
                Kind = ListRowKind.SectionHeader,
                EntryIndex = -1,
                Label = $"PINNED · {pinnedCount}",
                Y = y,
                Height = sectionH
            });
            y += sectionH;

            for (int i = 0; i < pinnedCount; i++)
            {
                _visualRows.Add(new ListVisualRow
                {
                    Kind = ListRowKind.Entry,
                    EntryIndex = i,
                    Y = y,
                    Height = rowH
                });
                y += rowH + rowGap;
            }

            if (pinnedCount < _filteredItems.Count)
            {
                _visualRows.Add(new ListVisualRow
                {
                    Kind = ListRowKind.Divider,
                    EntryIndex = -1,
                    Y = y,
                    Height = dividerH
                });
                y += dividerH;

                _visualRows.Add(new ListVisualRow
                {
                    Kind = ListRowKind.SectionHeader,
                    EntryIndex = -1,
                    Label = "RECENT",
                    Y = y,
                    Height = sectionH
                });
                y += sectionH;
            }
        }

        for (int i = pinnedCount; i < _filteredItems.Count; i++)
        {
            _visualRows.Add(new ListVisualRow
            {
                Kind = ListRowKind.Entry,
                EntryIndex = i,
                Y = y,
                Height = rowH
            });
            y += rowH + rowGap;
        }

        _listContentHeight = y + Scale(6);
        _scrollOffset = Math.Clamp(_scrollOffset, 0, MaxScrollOffset);
        UpdateScrollbarGeometry();
    }

    private int MaxScrollOffset => Math.Max(0, _listContentHeight - _listViewportRect.Height);

    private void UpdateScrollbarGeometry()
    {
        int maxScroll = MaxScrollOffset;
        if (maxScroll <= 0 || _listViewportRect.Height <= Scale(20))
        {
            _scrollTrackRect = Rectangle.Empty;
            _scrollThumbRect = Rectangle.Empty;
            return;
        }

        _scrollOffset = Math.Clamp(_scrollOffset, 0, maxScroll);

        int gutterW = Scale(10);
        int insetV = Scale(6);
        _scrollTrackRect = new Rectangle(
            _listViewportRect.Right - gutterW,
            _listViewportRect.Top + insetV,
            gutterW,
            Math.Max(Scale(20), _listViewportRect.Height - insetV * 2));

        double visibleRatio = _listViewportRect.Height / (double)_listContentHeight;
        int thumbH = Math.Clamp(
            (int)Math.Round(_scrollTrackRect.Height * visibleRatio),
            Scale(28),
            _scrollTrackRect.Height);

        double scrollRatio = _scrollOffset / (double)maxScroll;
        int thumbY = _scrollTrackRect.Top + (int)Math.Round(scrollRatio * (_scrollTrackRect.Height - thumbH));
        int thumbW = (_hoveredScrollbar || _isDraggingScrollbar) ? Scale(6) : Scale(4);

        _scrollThumbRect = new Rectangle(
            _listViewportRect.Right - Scale(3) - thumbW,
            thumbY,
            thumbW,
            thumbH);
    }

    private void EnsureSelectedVisible()
    {
        if (_selectedIndex < 0)
            return;

        if (_selectedIndex == 0)
        {
            _scrollOffset = 0;
            UpdateScrollbarGeometry();
            return;
        }

        for (int i = 0; i < _visualRows.Count; i++)
        {
            ListVisualRow row = _visualRows[i];
            if (row.Kind == ListRowKind.Entry && row.EntryIndex == _selectedIndex)
            {
                int margin = Scale(6);
                if (row.Y - margin < _scrollOffset)
                {
                    _scrollOffset = Math.Max(0, row.Y - margin);
                }
                else if (row.Y + row.Height + margin > _scrollOffset + _listViewportRect.Height)
                {
                    _scrollOffset = Math.Min(MaxScrollOffset, row.Y + row.Height + margin - _listViewportRect.Height);
                }

                UpdateScrollbarGeometry();
                return;
            }
        }
    }

    private DisplayEntry? GetSelectedEntry()
    {
        return (_selectedIndex >= 0 && _selectedIndex < _filteredItems.Count)
            ? _filteredItems[_selectedIndex]
            : null;
    }

    private void SyncPreviewContent(bool forceRefresh)
    {
        DisplayEntry? active = GetSelectedEntry();
        if (active == null)
        {
            _previewCachedSourceText = null;
            _previewPrettyJson = null;
            _previewPrettyActive = false;
            _previewMonoOverride = null;
            _previewIsTruncated = false;
            ReleasePreviewImage();
            if (_previewBox.Visible)
            {
                _previewBox.Visible = false;
                _previewBox.Text = string.Empty;
            }
            RecalculateLayout();
            return;
        }

        if (active.Item.IsImage)
        {
            _previewCachedSourceText = null;
            _previewPrettyJson = null;
            _previewPrettyActive = false;
            _previewMonoOverride = null;
            _previewIsTruncated = false;
            if (_previewBox.Visible)
            {
                _previewBox.Visible = false;
                _previewBox.Text = string.Empty;
            }

            string? fileName = active.Item.ImageFileName;
            if (forceRefresh || !string.Equals(_previewCachedImageFile, fileName, StringComparison.OrdinalIgnoreCase))
            {
                ReleasePreviewImage();
                _previewCachedImageFile = fileName;
                string? fullPath = _store.GetImagePath(active.Item);
                if (!string.IsNullOrEmpty(fullPath))
                {
                    _previewImage = LoadDetachedBitmap(fullPath);
                }
            }

            RecalculateLayout();
            return;
        }

        // Switching from image to text releases the full-res preview bitmap immediately
        ReleasePreviewImage();

        bool itemChanged = !string.Equals(_previewCachedSourceText, active.Item.Text, StringComparison.Ordinal);
        if (itemChanged)
        {
            _previewCachedSourceText = active.Item.Text;
            _previewPrettyJson = TryFormatJson(active.Item.Text);
            _previewPrettyActive = false;
            _previewMonoOverride = null;
        }

        if (!itemChanged && !forceRefresh)
            return;

        string source = (_previewPrettyActive && _previewPrettyJson != null)
            ? _previewPrettyJson
            : active.Item.Text;

        string normalized = Regex.Replace(source, @"\r\n|\n|\r", Environment.NewLine);
        _previewIsTruncated = normalized.Length > PreviewMaxChars;
        string display = _previewIsTruncated ? normalized[..PreviewMaxChars] : normalized;

        bool useMono = _previewMonoOverride ?? active.PreferMonospace;
        _previewBox.WordWrap = _previewWordWrap;
        _previewBox.ScrollBars = _previewWordWrap ? RichTextBoxScrollBars.Vertical : RichTextBoxScrollBars.Both;
        _previewBox.Font = useMono ? _previewMonoFont : _previewSansFont;
        _previewBox.BackColor = _palette.PreviewBack;
        _previewBox.ForeColor = _palette.TextPrimary;
        _previewBox.Text = display;
        _previewBox.SelectionStart = 0;
        _previewBox.SelectionLength = 0;

        RecalculateLayout();
    }

    private Bitmap? GetOrCreateThumbnail(HistoryItem item)
    {
        if (!item.IsImage || string.IsNullOrWhiteSpace(item.ImageFileName))
            return null;

        if (_thumbCache.TryGetValue(item.ImageFileName, out Bitmap? cached))
            return cached;

        string? path = _store.GetImagePath(item);
        if (string.IsNullOrEmpty(path) || !File.Exists(path))
            return null;

        try
        {
            byte[] bytes = File.ReadAllBytes(path);
            using var ms = new MemoryStream(bytes);
            using var source = Image.FromStream(ms);

            int size = Math.Max(20, Scale(22));
            var thumb = new Bitmap(size, size);
            using (Graphics g = Graphics.FromImage(thumb))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.Clear(Color.Transparent);

                // Center-crop square cover fit
                float scale = Math.Max(size / (float)source.Width, size / (float)source.Height);
                float drawW = source.Width * scale;
                float drawH = source.Height * scale;
                float dx = (size - drawW) / 2f;
                float dy = (size - drawH) / 2f;
                g.DrawImage(source, dx, dy, drawW, drawH);
            }

            _thumbCache[item.ImageFileName] = thumb;
            return thumb;
        }
        catch
        {
            return null;
        }
    }

    private void PruneThumbCache()
    {
        if (_thumbCache.Count == 0)
            return;

        var activeFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < _allItems.Count; i++)
        {
            if (_allItems[i].IsImage && !string.IsNullOrWhiteSpace(_allItems[i].ImageFileName))
            {
                activeFiles.Add(_allItems[i].ImageFileName!);
            }
        }

        List<string>? toRemove = null;
        foreach (string key in _thumbCache.Keys)
        {
            if (!activeFiles.Contains(key))
            {
                toRemove ??= new List<string>();
                toRemove.Add(key);
            }
        }

        if (toRemove != null)
        {
            foreach (string key in toRemove)
            {
                _thumbCache[key].Dispose();
                _thumbCache.Remove(key);
            }
        }
    }

    private void ClearThumbCache()
    {
        foreach (Bitmap bmp in _thumbCache.Values)
        {
            bmp.Dispose();
        }
        _thumbCache.Clear();
    }

    private static Bitmap? LoadDetachedBitmap(string path)
    {
        try
        {
            if (!File.Exists(path))
                return null;
            byte[] bytes = File.ReadAllBytes(path);
            using var ms = new MemoryStream(bytes);
            using var tmp = Image.FromStream(ms);
            return new Bitmap(tmp);
        }
        catch
        {
            return null;
        }
    }

    private void Surface_Paint(object? sender, PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

        g.Clear(_palette.WindowBack);

        DrawHeader(g);
        DrawListPane(g);
        DrawPreviewPane(g);
        DrawFooter(g);

        using (var divPen = new Pen(_palette.Divider, 1f))
        {
            g.DrawLine(divPen, _splitX, _headerRect.Bottom, _splitX, _footerRect.Top);
        }

        if (!_hasNativeDwmBorder)
        {
            using var borderPen = new Pen(_palette.WindowBorder, 1f);
            g.DrawRectangle(borderPen, 0, 0, ClientSize.Width - 1, ClientSize.Height - 1);
        }
    }

    private void DrawHeader(Graphics g)
    {
        using (var bg = new SolidBrush(_palette.HeaderBack))
        {
            g.FillRectangle(bg, _headerRect);
        }

        float stroke = ScaleF(1.35f);

        Color searchIconColor = _searchBox.Focused ? _palette.TextPrimary : _palette.TextMuted;
        UiIcons.DrawSearch(g, _searchIconRect, searchIconColor, stroke);

        if (_searchBox.TextLength > 0)
        {
            if (_hoveredTarget == HitTarget.SearchClear)
            {
                UiIcons.FillRoundedRect(g, _searchClearRect, Scale(5), _palette.ControlHoverBack);
            }
            UiIcons.DrawClose(
                g,
                _searchClearRect,
                _hoveredTarget == HitTarget.SearchClear ? _palette.TextStrong : _palette.TextSecondary,
                ScaleF(1.25f));
        }

        string countText = _activeSearchQuery.Length > 0
            ? $"{_filteredItems.Count} / {_allItems.Count}"
            : $"{_allItems.Count}";
        TextRenderer.DrawText(
            g,
            countText,
            _footerFont,
            _countRect,
            _palette.TextMuted,
            TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);

        using (var sepBrush = new SolidBrush(_palette.Divider))
        {
            g.FillRectangle(sepBrush, _headerDividerRect);
        }

        DrawHeaderIconButton(g, _btnThemeRect, _hoveredTarget == HitTarget.Theme, enabled: true, color =>
            UiIcons.DrawTheme(g, InsetRect(_btnThemeRect, Scale(6)), _store.Settings.Theme, color, stroke));

        bool canClear = _allItems.Count > 0;
        DrawHeaderIconButton(g, _btnClearRect, _hoveredTarget == HitTarget.ClearAll, enabled: canClear, color =>
            UiIcons.DrawTrash(g, InsetRect(_btnClearRect, Scale(6)), color, stroke));

        DrawHeaderIconButton(g, _btnCloseRect, _hoveredTarget == HitTarget.Close, enabled: true, color =>
            UiIcons.DrawClose(g, InsetRect(_btnCloseRect, Scale(6)), color, stroke));

        using (var divPen = new Pen(_palette.Divider, 1f))
        {
            g.DrawLine(divPen, 0, _headerRect.Bottom - 1, _headerRect.Width, _headerRect.Bottom - 1);
        }

        if (_searchBox.Focused)
        {
            using var focusPen = new Pen(_palette.SearchFocusLine, 1f);
            g.DrawLine(focusPen, Scale(14), _headerRect.Bottom - 1, _headerDividerRect.Left - Scale(8), _headerRect.Bottom - 1);
        }
    }

    private void DrawHeaderIconButton(Graphics g, Rectangle rect, bool hovered, bool enabled, Action<Color> drawIcon)
    {
        if (hovered && enabled)
        {
            UiIcons.FillRoundedRect(g, rect, Scale(6), _palette.ControlHoverBack);
        }

        Color fg = !enabled
            ? _palette.Divider
            : hovered
                ? _palette.TextStrong
                : _palette.TextSecondary;

        drawIcon(fg);
    }

    private void DrawListPane(Graphics g)
    {
        using (var bg = new SolidBrush(_palette.ListBack))
        {
            g.FillRectangle(bg, _listViewportRect);
        }

        if (_filteredItems.Count == 0)
        {
            DrawListEmptyState(g);
            return;
        }

        GraphicsState saved = g.Save();
        g.SetClip(_listViewportRect);

        try
        {
            int insetL = Scale(8);
            int insetR = MaxScrollOffset > 0 ? Scale(12) : Scale(8);
            int rowWidth = Math.Max(Scale(80), _listViewportRect.Width - insetL - insetR);

            for (int i = 0; i < _visualRows.Count; i++)
            {
                ListVisualRow row = _visualRows[i];
                int screenY = _listViewportRect.Top + row.Y - _scrollOffset;

                if (screenY + row.Height < _listViewportRect.Top)
                    continue;
                if (screenY > _listViewportRect.Bottom)
                    break;

                if (row.Kind == ListRowKind.SectionHeader)
                {
                    var labelRect = new Rectangle(insetL + Scale(10), screenY, rowWidth - Scale(12), row.Height);
                    TextRenderer.DrawText(
                        g,
                        row.Label ?? string.Empty,
                        _sectionFont,
                        labelRect,
                        _palette.TextMuted,
                        TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
                }
                else if (row.Kind == ListRowKind.Divider)
                {
                    int lineY = screenY + row.Height / 2;
                    using var divPen = new Pen(_palette.Divider, 1f);
                    g.DrawLine(divPen, insetL + Scale(8), lineY, _listViewportRect.Right - insetR - Scale(8), lineY);
                }
                else if (row.Kind == ListRowKind.Entry && row.EntryIndex >= 0 && row.EntryIndex < _filteredItems.Count)
                {
                    var rowRect = new Rectangle(insetL, screenY, rowWidth, row.Height);
                    DrawListRow(g, row.EntryIndex, _filteredItems[row.EntryIndex], rowRect);
                }
            }
        }
        finally
        {
            g.Restore(saved);
        }

        if (!_scrollThumbRect.IsEmpty)
        {
            Color thumbColor = (_hoveredScrollbar || _isDraggingScrollbar)
                ? _palette.ScrollThumbHover
                : _palette.ScrollThumb;
            UiIcons.FillRoundedRect(g, _scrollThumbRect, _scrollThumbRect.Width / 2, thumbColor);
        }
    }

    private void DrawListRow(Graphics g, int index, DisplayEntry entry, Rectangle rect)
    {
        bool isSelected = index == _selectedIndex;
        bool isHovered = index == _hoveredIndex;
        bool isPinned = entry.Item.IsPinned;

        if (isSelected)
        {
            UiIcons.FillRoundedRect(g, rect, Scale(6), _palette.RowSelectedBack);

            int barH = Math.Max(Scale(12), rect.Height - Scale(16));
            var barRect = new Rectangle(rect.Left + Scale(3), rect.Top + (rect.Height - barH) / 2, Scale(2), barH);
            UiIcons.FillRoundedRect(g, barRect, Scale(1), _palette.RowIndicator);
        }
        else if (isHovered)
        {
            UiIcons.FillRoundedRect(g, rect, Scale(6), _palette.RowHoverBack);
        }

        // 1. Left uniform 22x22 category icon tile / thumbnail (monochrome at rest, semantic color ONLY on hover)
        int tileSize = Scale(22);
        var tileRect = new Rectangle(rect.Left + Scale(10), rect.Top + (rect.Height - tileSize) / 2, tileSize, tileSize);
        var glyphRect = InsetRect(tileRect, Scale(2));
        float iconStroke = ScaleF(1.45f);
        Color tileBack = isSelected ? _palette.ControlActiveBack : _palette.TagBack;
        Color iconColor = isHovered
            ? GetHoverCategoryColor(entry.Kind)
            : (isSelected ? _palette.TextStrong : _palette.TextPrimary);
        int textLeft = tileRect.Right + Scale(9);

        if (entry.Kind == ContentKind.Image)
        {
            DrawRowThumbnail(g, entry.Item, tileRect, iconColor, iconStroke);
        }
        else if (entry.Kind == ContentKind.Color && entry.HexColor.HasValue)
        {
            UiIcons.FillRoundedRect(g, tileRect, Scale(5), tileBack);
            int swSize = Scale(12);
            var swRect = new Rectangle(
                tileRect.Left + (tileRect.Width - swSize) / 2,
                tileRect.Top + (tileRect.Height - swSize) / 2,
                swSize,
                swSize);
            UiIcons.FillRoundedRect(g, swRect, Scale(3), entry.HexColor.Value);
            UiIcons.DrawRoundedRect(g, swRect, Scale(3), isHovered ? _palette.TextSecondary : _palette.WindowBorder, 1f);
        }
        else
        {
            UiIcons.FillRoundedRect(g, tileRect, Scale(5), tileBack);
            DrawCategoryVectorIcon(g, entry.Kind, glyphRect, iconColor, iconStroke);
        }

        // 2. Right zone: quiet age (+ subtle mini pin glyph for pinned items) at rest, borderless [Pin] [×] on hover
        int rightTextLimit;
        if (isHovered)
        {
            GetRowActionRects(rect, out Rectangle pinRect, out Rectangle delRect);
            rightTextLimit = pinRect.Left - Scale(6);

            if (_hoveredOnPin)
            {
                UiIcons.FillRoundedRect(g, pinRect, Scale(5), _palette.ControlHoverBack);
            }
            UiIcons.DrawPushpin(
                g,
                InsetRect(pinRect, Scale(3)),
                (_hoveredOnPin || isPinned) ? _palette.TextStrong : _palette.TextSecondary,
                filled: isPinned,
                ScaleF(1.2f));

            if (_hoveredOnDelete)
            {
                UiIcons.FillRoundedRect(g, delRect, Scale(5), _palette.ControlHoverBack);
            }
            UiIcons.DrawClose(
                g,
                InsetRect(delRect, Scale(4)),
                _hoveredOnDelete ? _palette.TextStrong : _palette.TextSecondary,
                ScaleF(1.25f));
        }
        else
        {
            int ageW = Scale(32);
            var ageRect = new Rectangle(rect.Right - Scale(10) - ageW, rect.Top, ageW, rect.Height);
            rightTextLimit = ageRect.Left - Scale(6);

            if (isPinned)
            {
                int miniPin = Scale(12);
                var miniPinRect = new Rectangle(ageRect.Left - miniPin - Scale(2), rect.Top + (rect.Height - miniPin) / 2, miniPin, miniPin);
                UiIcons.DrawPushpin(g, miniPinRect, isSelected ? _palette.TextSecondary : _palette.TextMuted, filled: true, ScaleF(1.05f));
                rightTextLimit = miniPinRect.Left - Scale(6);
            }

            TextRenderer.DrawText(
                g,
                FormatRelativeAge(entry.Item.CopiedAtUtc),
                _ageFont,
                ageRect,
                isSelected ? _palette.TextSecondary : _palette.TextMuted,
                TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        }

        // 3. Clean single-line row text
        int textWidth = Math.Max(Scale(24), rightTextLimit - textLeft);
        var textRect = new Rectangle(textLeft, rect.Top, textWidth, rect.Height);
        Color textColor = isSelected ? _palette.TextStrong : _palette.TextPrimary;

        string displayTitle = _activeSearchQuery.Length > 0 ? entry.SearchDisplayTitle : entry.RowTitle;
        DrawRowTextWithOptionalMatch(g, displayTitle, textRect, textColor);
    }

    private Color GetHoverCategoryColor(ContentKind kind)
    {
        return kind switch
        {
            ContentKind.Url => _palette.HoverUrl,
            ContentKind.Email => _palette.HoverEmail,
            ContentKind.Path => _palette.HoverPath,
            ContentKind.Command => _palette.HoverCommand,
            ContentKind.Sql => _palette.HoverSql,
            ContentKind.Json => _palette.HoverJson,
            ContentKind.Markup => _palette.HoverMarkup,
            ContentKind.Code => _palette.HoverCode,
            ContentKind.KeyId => _palette.HoverKeyId,
            ContentKind.Network => _palette.HoverNetwork,
            ContentKind.MultiLine => _palette.HoverMultiLine,
            _ => _palette.HoverText
        };
    }

    private static void DrawCategoryVectorIcon(Graphics g, ContentKind kind, Rectangle glyphRect, Color color, float stroke)
    {
        switch (kind)
        {
            case ContentKind.Url:
                UiIcons.DrawLink(g, glyphRect, color, stroke);
                break;
            case ContentKind.Email:
                UiIcons.DrawEmail(g, glyphRect, color, stroke);
                break;
            case ContentKind.Path:
                UiIcons.DrawFolder(g, glyphRect, color, stroke);
                break;
            case ContentKind.Command:
                UiIcons.DrawTerminal(g, glyphRect, color, stroke);
                break;
            case ContentKind.Sql:
                UiIcons.DrawDatabase(g, glyphRect, color, stroke);
                break;
            case ContentKind.Json:
                UiIcons.DrawJsonBraces(g, glyphRect, color, stroke);
                break;
            case ContentKind.Markup:
                UiIcons.DrawMarkupTag(g, glyphRect, color, stroke);
                break;
            case ContentKind.Code:
                UiIcons.DrawCode(g, glyphRect, color, stroke);
                break;
            case ContentKind.KeyId:
                UiIcons.DrawKey(g, glyphRect, color, stroke);
                break;
            case ContentKind.Network:
                UiIcons.DrawNetwork(g, glyphRect, color, stroke);
                break;
            case ContentKind.MultiLine:
                UiIcons.DrawMultiLine(g, glyphRect, color, stroke);
                break;
            default:
                UiIcons.DrawTextT(g, glyphRect, color, stroke);
                break;
        }
    }

    private void DrawRowThumbnail(Graphics g, HistoryItem item, Rectangle thumbRect, Color fallbackColor, float stroke)
    {
        Bitmap? thumb = GetOrCreateThumbnail(item);
        if (thumb == null)
        {
            UiIcons.DrawImageGlyph(g, thumbRect, fallbackColor, stroke);
            return;
        }

        GraphicsState state = g.Save();
        try
        {
            using GraphicsPath clipPath = UiIcons.CreateRoundedPath(thumbRect, Scale(4));
            g.SetClip(clipPath, CombineMode.Intersect);
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.DrawImage(thumb, thumbRect);
        }
        finally
        {
            g.Restore(state);
        }

        UiIcons.DrawRoundedRect(g, thumbRect, Scale(4), _palette.WindowBorder, 1f);
    }

    private void DrawRowTextWithOptionalMatch(Graphics g, string text, Rectangle textRect, Color textColor)
    {
        if (_activeSearchQuery.Length == 0)
        {
            TextRenderer.DrawText(
                g,
                text,
                _rowFont,
                textRect,
                textColor,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            return;
        }

        int matchIdx = text.IndexOf(_activeSearchQuery, StringComparison.OrdinalIgnoreCase);
        if (matchIdx < 0)
        {
            TextRenderer.DrawText(
                g,
                text,
                _rowFont,
                textRect,
                textColor,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            return;
        }

        const TextFormatFlags measureFlags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;
        const TextFormatFlags drawFlags = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix;
        var unlimited = new Size(int.MaxValue, textRect.Height);

        string prefix = text[..matchIdx];
        string match = text.Substring(matchIdx, _activeSearchQuery.Length);
        string suffix = text[(matchIdx + _activeSearchQuery.Length)..];

        int prefixW = prefix.Length > 0 ? TextRenderer.MeasureText(g, prefix, _rowFont, unlimited, measureFlags).Width : 0;
        if (prefixW >= textRect.Width - Scale(12))
        {
            TextRenderer.DrawText(
                g,
                text,
                _rowFont,
                textRect,
                textColor,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            return;
        }

        GraphicsState clipState = g.Save();
        g.SetClip(textRect, CombineMode.Intersect);
        try
        {
            int curX = textRect.Left;

            if (prefix.Length > 0)
            {
                var pRect = new Rectangle(curX, textRect.Top, prefixW + Scale(2), textRect.Height);
                TextRenderer.DrawText(g, prefix, _rowFont, pRect, textColor, drawFlags);
                curX += prefixW;
            }

            int matchW = TextRenderer.MeasureText(g, match, _rowMatchFont, unlimited, measureFlags).Width;
            int availForMatch = Math.Max(0, textRect.Right - curX);
            int drawMatchW = Math.Min(matchW, availForMatch);

            if (drawMatchW > 0)
            {
                int pillH = Scale(20);
                var pillRect = new Rectangle(
                    Math.Max(textRect.Left, curX - Scale(1)),
                    textRect.Top + (textRect.Height - pillH) / 2,
                    Math.Min(drawMatchW + Scale(2), textRect.Right - curX + Scale(1)),
                    pillH);
                UiIcons.FillRoundedRect(g, pillRect, Scale(3), _palette.MatchHighlightBack);

                var mRect = new Rectangle(curX, textRect.Top, availForMatch, textRect.Height);
                TextRenderer.DrawText(
                    g,
                    match,
                    _rowMatchFont,
                    mRect,
                    _palette.TextStrong,
                    drawFlags | TextFormatFlags.EndEllipsis);
                curX += matchW + Scale(1);
            }

            if (suffix.Length > 0 && curX < textRect.Right - Scale(4))
            {
                var sRect = new Rectangle(curX, textRect.Top, textRect.Right - curX, textRect.Height);
                TextRenderer.DrawText(
                    g,
                    suffix,
                    _rowFont,
                    sRect,
                    textColor,
                    drawFlags | TextFormatFlags.EndEllipsis);
            }
        }
        finally
        {
            g.Restore(clipState);
        }
    }

    private void DrawListEmptyState(Graphics g)
    {
        int iconSize = Scale(34);
        int cx = _listViewportRect.Left + _listViewportRect.Width / 2;
        int cy = _listViewportRect.Top + _listViewportRect.Height / 2 - Scale(18);

        var iconRect = new Rectangle(cx - iconSize / 2, cy - iconSize / 2, iconSize, iconSize);
        if (_activeSearchQuery.Length > 0)
        {
            UiIcons.DrawSearch(g, iconRect, _palette.Divider, ScaleF(1.6f));
        }
        else
        {
            UiIcons.DrawEmptyClipboard(g, iconRect, _palette.Divider, ScaleF(1.5f));
        }

        string title = _allItems.Count == 0 ? "Nothing copied yet" : "No matching items";
        string sub = _allItems.Count == 0
            ? "Copy text or screenshots (Ctrl+C / Win+Shift+S) to save them here."
            : "Try another keyword or press Esc to reset.";

        var titleRect = new Rectangle(_listViewportRect.Left + Scale(20), iconRect.Bottom + Scale(12), _listViewportRect.Width - Scale(40), Scale(22));
        TextRenderer.DrawText(
            g,
            title,
            _emptyTitleFont,
            titleRect,
            _palette.TextSecondary,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);

        var subRect = new Rectangle(_listViewportRect.Left + Scale(24), titleRect.Bottom + Scale(2), _listViewportRect.Width - Scale(48), Scale(36));
        TextRenderer.DrawText(
            g,
            sub,
            _footerFont,
            subRect,
            _palette.TextMuted,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.Top | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
    }

    private void DrawPreviewPane(Graphics g)
    {
        using (var bg = new SolidBrush(_palette.PreviewBack))
        {
            g.FillRectangle(bg, _previewPaneRect);
        }

        DisplayEntry? active = GetSelectedEntry();
        if (active == null)
        {
            var emptyRect = new Rectangle(
                _previewPaneRect.Left + Scale(24),
                _previewPaneRect.Top,
                _previewPaneRect.Width - Scale(48),
                _previewPaneRect.Height);
            TextRenderer.DrawText(
                g,
                "Select an item to preview its full contents",
                _metaFont,
                emptyRect,
                _palette.TextMuted,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            return;
        }

        // 1. Top quiet meta & format bar
        int padL = Scale(16);
        int tagH = Scale(20);
        int tagW = TextRenderer.MeasureText(g, active.TypeTag, _tagFont, new Size(int.MaxValue, tagH), TextFormatFlags.NoPadding).Width + Scale(12);
        var tagRect = new Rectangle(_previewMetaRect.Left + padL, _previewMetaRect.Top + (_previewMetaRect.Height - tagH) / 2, tagW, tagH);

        UiIcons.FillRoundedRect(g, tagRect, Scale(4), _palette.TagBack);
        TextRenderer.DrawText(
            g,
            active.TypeTag,
            _tagFont,
            tagRect,
            _palette.TextSecondary,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);

        string ageLabel = FormatPreviewTime(active.Item.CopiedAtUtc);
        string metaText;
        int toggleLeftEdge;

        if (active.Item.IsImage)
        {
            metaText = $"{ageLabel}  ·  {active.Item.ImageWidth} × {active.Item.ImageHeight}  ·  {FormatFileSize(active.Item.ImageByteSize)}";
            toggleLeftEdge = _btnSaveImageRect.Left - Scale(8);

            // Borderless ghost Save button
            bool saveHover = _hoveredTarget == HitTarget.PreviewSaveImage;
            if (saveHover)
            {
                UiIcons.FillRoundedRect(g, _btnSaveImageRect, Scale(5), _palette.ControlHoverBack);
            }
            Color saveFg = saveHover ? _palette.TextStrong : _palette.TextSecondary;
            var saveIconRect = new Rectangle(_btnSaveImageRect.Left + Scale(7), _btnSaveImageRect.Top + (_btnSaveImageRect.Height - Scale(13)) / 2, Scale(13), Scale(13));
            UiIcons.DrawSave(g, saveIconRect, saveFg, ScaleF(1.2f));
            var saveTextRect = new Rectangle(saveIconRect.Right + Scale(4), _btnSaveImageRect.Top, _btnSaveImageRect.Right - saveIconRect.Right - Scale(4), _btnSaveImageRect.Height);
            TextRenderer.DrawText(
                g,
                "Save",
                _tagFont,
                saveTextRect,
                saveFg,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        }
        else
        {
            string linesLabel = active.LineCount == 1 ? "1 line" : $"{active.LineCount:N0} lines";
            metaText = $"{ageLabel}  ·  {active.Item.Text.Length:N0} chars  ·  {linesLabel}";
            toggleLeftEdge = (_btnJsonRect.IsEmpty ? _btnMonoRect.Left : _btnJsonRect.Left) - Scale(8);

            if (!_btnJsonRect.IsEmpty)
            {
                DrawGhostToggle(g, _btnJsonRect, "JSON", _hoveredTarget == HitTarget.PreviewJson, _previewPrettyActive);
            }

            bool isMono = _previewMonoOverride ?? active.PreferMonospace;
            DrawGhostToggle(g, _btnMonoRect, "Mono", _hoveredTarget == HitTarget.PreviewMono, isMono);
            DrawGhostToggle(g, _btnWrapRect, "Wrap", _hoveredTarget == HitTarget.PreviewWrap, _previewWordWrap);
        }

        var metaTextRect = new Rectangle(
            tagRect.Right + Scale(10),
            _previewMetaRect.Top,
            Math.Max(Scale(40), toggleLeftEdge - tagRect.Right - Scale(10)),
            _previewMetaRect.Height);
        TextRenderer.DrawText(
            g,
            metaText,
            _metaFont,
            metaTextRect,
            _palette.TextMuted,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

        using (var divPen = new Pen(_palette.Divider, 1f))
        {
            g.DrawLine(divPen, _previewMetaRect.Left + Scale(14), _previewMetaRect.Bottom, _previewMetaRect.Right - Scale(14), _previewMetaRect.Bottom);
        }

        // 2. Live image preview body
        if (active.Item.IsImage)
        {
            DrawImagePreviewBody(g);
            return;
        }

        // 3. Conditional #HEX color swatch banner
        if (!_previewColorBannerRect.IsEmpty && active.HexColor.HasValue)
        {
            Color c = active.HexColor.Value;
            UiIcons.FillRoundedRect(g, _previewColorBannerRect, Scale(8), _palette.ListBack);
            UiIcons.DrawRoundedRect(g, _previewColorBannerRect, Scale(8), _palette.Divider, 1f);

            int swSize = Scale(38);
            var swRect = new Rectangle(
                _previewColorBannerRect.Left + Scale(10),
                _previewColorBannerRect.Top + (_previewColorBannerRect.Height - swSize) / 2,
                swSize,
                swSize);
            UiIcons.FillRoundedRect(g, swRect, Scale(6), c);
            UiIcons.DrawRoundedRect(g, swRect, Scale(6), _palette.WindowBorder, 1f);

            int infoX = swRect.Right + Scale(12);
            int infoW = Math.Max(Scale(60), _previewColorBannerRect.Right - infoX - Scale(12));
            var hexRect = new Rectangle(infoX, swRect.Top, infoW, Scale(20));
            TextRenderer.DrawText(
                g,
                active.NormalizedHex ?? $"#{c.R:X2}{c.G:X2}{c.B:X2}",
                _colorHexFont,
                hexRect,
                _palette.TextStrong,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);

            var rgbRect = new Rectangle(infoX, hexRect.Bottom, infoW, Scale(18));
            TextRenderer.DrawText(
                g,
                $"rgb({c.R}, {c.G}, {c.B})",
                _metaFont,
                rgbRect,
                _palette.TextSecondary,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        }

        // 4. Optional truncation notice
        if (_previewIsTruncated && !_previewTruncateNoteRect.IsEmpty)
        {
            TextRenderer.DrawText(
                g,
                $"Preview truncated at {PreviewMaxChars:N0} chars — click Expand for full view",
                _footerFont,
                _previewTruncateNoteRect,
                _palette.TextMuted,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }
    }

    private void DrawImagePreviewBody(Graphics g)
    {
        if (_previewImage == null)
        {
            TextRenderer.DrawText(
                g,
                "Image preview unavailable",
                _metaFont,
                _previewBodyRect,
                _palette.TextMuted,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
            return;
        }

        // Subtle recessed matte backdrop frame
        UiIcons.FillRoundedRect(g, _previewBodyRect, Scale(8), _palette.ListBack);
        UiIcons.DrawRoundedRect(g, _previewBodyRect, Scale(8), _palette.Divider, 1f);

        int innerPad = Scale(12);
        int availW = Math.Max(Scale(24), _previewBodyRect.Width - innerPad * 2);
        int availH = Math.Max(Scale(24), _previewBodyRect.Height - innerPad * 2);

        // Fit inside preview without upscaling small screenshots past crisp 1:1
        float scale = Math.Min(1f, Math.Min(availW / (float)_previewImage.Width, availH / (float)_previewImage.Height));
        int drawW = Math.Max(1, (int)Math.Round(_previewImage.Width * scale));
        int drawH = Math.Max(1, (int)Math.Round(_previewImage.Height * scale));

        var imgRect = new Rectangle(
            _previewBodyRect.Left + (_previewBodyRect.Width - drawW) / 2,
            _previewBodyRect.Top + (_previewBodyRect.Height - drawH) / 2,
            drawW,
            drawH);

        GraphicsState state = g.Save();
        try
        {
            int radius = Scale(4);
            using GraphicsPath clipPath = UiIcons.CreateRoundedPath(imgRect, radius);
            g.SetClip(clipPath, CombineMode.Intersect);
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.DrawImage(_previewImage, imgRect);
        }
        finally
        {
            g.Restore(state);
        }

        UiIcons.DrawRoundedRect(g, imgRect, Scale(4), _palette.WindowBorder, 1f);
    }

    private void DrawGhostToggle(Graphics g, Rectangle rect, string label, bool hovered, bool active)
    {
        if (active)
        {
            UiIcons.FillRoundedRect(g, rect, Scale(5), _palette.ControlActiveBack);
        }
        else if (hovered)
        {
            UiIcons.FillRoundedRect(g, rect, Scale(5), _palette.ControlHoverBack);
        }

        Color fg = active
            ? _palette.TextStrong
            : hovered
                ? _palette.TextPrimary
                : _palette.TextMuted;

        TextRenderer.DrawText(
            g,
            label,
            _tagFont,
            rect,
            fg,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
    }

    private void DrawFooter(Graphics g)
    {
        using (var bg = new SolidBrush(_palette.FooterBack))
        {
            g.FillRectangle(bg, _footerRect);
        }

        using (var divPen = new Pen(_palette.Divider, 1f))
        {
            g.DrawLine(divPen, 0, _footerRect.Top, _footerRect.Width, _footerRect.Top);
        }

        string leftText;
        Color leftColor;

        if (!string.IsNullOrEmpty(_transientStatus))
        {
            leftText = _transientStatus;
            leftColor = _palette.TextPrimary;
        }
        else
        {
            string? hoverHint = GetContextualHoverHint();
            if (hoverHint != null)
            {
                leftText = hoverHint;
                leftColor = _palette.TextSecondary;
            }
            else
            {
                leftText = "Enter: Copy  ·  Right-Click: Pin  ·  Ctrl+Click: Full";
                leftColor = _palette.TextMuted;
            }
        }

        TextRenderer.DrawText(
            g,
            leftText,
            _footerFont,
            _footerStatusRect,
            leftColor,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

        DisplayEntry? active = GetSelectedEntry();
        if (active == null)
            return;

        float stroke = ScaleF(1.25f);

        bool isPinned = active.Item.IsPinned;
        bool pinHover = _hoveredTarget == HitTarget.PreviewPin;
        if (isPinned)
        {
            UiIcons.FillRoundedRect(g, _btnPreviewPinRect, Scale(6), pinHover ? _palette.ControlActiveBack : _palette.TagBack);
        }
        else if (pinHover)
        {
            UiIcons.FillRoundedRect(g, _btnPreviewPinRect, Scale(6), _palette.ControlHoverBack);
        }

        Color pinFg = (isPinned || pinHover) ? _palette.TextStrong : _palette.TextSecondary;
        var pinIconRect = new Rectangle(_btnPreviewPinRect.Left + Scale(8), _btnPreviewPinRect.Top + (_btnPreviewPinRect.Height - Scale(14)) / 2, Scale(14), Scale(14));
        UiIcons.DrawPushpin(g, pinIconRect, pinFg, filled: isPinned, stroke);
        var pinTextRect = new Rectangle(pinIconRect.Right + Scale(4), _btnPreviewPinRect.Top, _btnPreviewPinRect.Right - pinIconRect.Right - Scale(6), _btnPreviewPinRect.Height);
        TextRenderer.DrawText(
            g,
            isPinned ? "Pinned" : "Pin",
            _buttonFont,
            pinTextRect,
            pinFg,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);

        bool expHover = _hoveredTarget == HitTarget.PreviewExpand;
        if (expHover)
        {
            UiIcons.FillRoundedRect(g, _btnPreviewExpandRect, Scale(6), _palette.ControlHoverBack);
        }

        Color expFg = expHover ? _palette.TextStrong : _palette.TextSecondary;
        var expIconRect = new Rectangle(_btnPreviewExpandRect.Left + Scale(8), _btnPreviewExpandRect.Top + (_btnPreviewExpandRect.Height - Scale(14)) / 2, Scale(14), Scale(14));
        UiIcons.DrawExpand(g, expIconRect, expFg, stroke);
        var expTextRect = new Rectangle(expIconRect.Right + Scale(4), _btnPreviewExpandRect.Top, _btnPreviewExpandRect.Right - expIconRect.Right - Scale(6), _btnPreviewExpandRect.Height);
        TextRenderer.DrawText(
            g,
            "Expand",
            _buttonFont,
            expTextRect,
            expFg,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);

        bool copyHover = _hoveredTarget == HitTarget.PreviewCopy;
        UiIcons.FillRoundedRect(
            g,
            _btnPreviewCopyRect,
            Scale(6),
            copyHover ? _palette.PrimaryButtonHoverBack : _palette.PrimaryButtonBack);

        var copyIconRect = new Rectangle(_btnPreviewCopyRect.Left + Scale(12), _btnPreviewCopyRect.Top + (_btnPreviewCopyRect.Height - Scale(14)) / 2, Scale(14), Scale(14));
        UiIcons.DrawCopy(g, copyIconRect, _palette.PrimaryButtonText, stroke);
        var copyTextRect = new Rectangle(copyIconRect.Right + Scale(5), _btnPreviewCopyRect.Top, _btnPreviewCopyRect.Right - copyIconRect.Right - Scale(8), _btnPreviewCopyRect.Height);
        TextRenderer.DrawText(
            g,
            "Copy",
            _buttonFont,
            copyTextRect,
            _palette.PrimaryButtonText,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
    }

    private string? GetContextualHoverHint()
    {
        if (_hoveredOnDelete)
            return "Delete item from history";
        if (_hoveredOnPin && _hoveredIndex >= 0 && _hoveredIndex < _filteredItems.Count)
            return _filteredItems[_hoveredIndex].Item.IsPinned ? "Unpin item" : "Pin item to top";

        return _hoveredTarget switch
        {
            HitTarget.Theme => $"Theme: {_store.Settings.Theme} (click to cycle)",
            HitTarget.ClearAll => _store.UnpinnedCount > 0 ? "Clear unpinned history" : "Clear pinned history",
            HitTarget.Close => "Close (Esc)",
            HitTarget.SearchClear => "Clear search filter",
            HitTarget.PreviewJson => _previewPrettyActive ? "Show raw JSON" : "Format JSON (pretty-print)",
            HitTarget.PreviewMono => "Toggle monospace / sans-serif font",
            HitTarget.PreviewWrap => _previewWordWrap ? "Disable word wrap" : "Enable word wrap",
            HitTarget.PreviewSaveImage => "Save image as PNG file",
            HitTarget.PreviewPin => GetSelectedEntry()?.Item.IsPinned == true ? "Unpin item (Ctrl+P)" : "Pin item to top (Ctrl+P)",
            HitTarget.PreviewExpand => GetSelectedEntry()?.Item.IsImage == true ? "Open full-size image viewer (Ctrl+Enter)" : "Open full-text viewer (Ctrl+Enter)",
            HitTarget.PreviewCopy => "Copy to clipboard (Enter)",
            _ => null
        };
    }

    private void Surface_MouseMove(object? sender, MouseEventArgs e)
    {
        Point pt = e.Location;

        if (_isDraggingScrollbar)
        {
            int trackSpan = Math.Max(1, _scrollTrackRect.Height - _scrollThumbRect.Height);
            int deltaY = pt.Y - _scrollDragStartY;
            int nextOffset = _scrollDragStartOffset + (int)Math.Round(deltaY * (MaxScrollOffset / (double)trackSpan));
            int clamped = Math.Clamp(nextOffset, 0, MaxScrollOffset);
            if (clamped != _scrollOffset)
            {
                _scrollOffset = clamped;
                UpdateScrollbarGeometry();
                _surface.Invalidate(_listViewportRect);
            }
            return;
        }

        bool mouseMoved = pt != _lastMousePoint;
        _lastMousePoint = pt;
        if (mouseMoved)
        {
            _suppressHoverUntilMouseMove = false;
        }

        HitTarget nextTarget = HitTestControls(pt);
        bool nextScrollHover = nextTarget == HitTarget.Scrollbar;

        int nextHoveredIdx = -1;
        bool nextOnPin = false;
        bool nextOnDelete = false;

        if (!_suppressHoverUntilMouseMove && nextTarget == HitTarget.None && _listViewportRect.Contains(pt))
        {
            if (HitTestListRow(pt, out int entryIdx, out Rectangle rowRect))
            {
                nextHoveredIdx = entryIdx;
                GetRowActionRects(rowRect, out Rectangle pinRect, out Rectangle delRect);
                nextOnPin = pinRect.Contains(pt);
                nextOnDelete = delRect.Contains(pt);
            }
        }

        bool selectionChanged = false;
        if (nextHoveredIdx >= 0 && nextHoveredIdx != _selectedIndex)
        {
            _selectedIndex = nextHoveredIdx;
            selectionChanged = true;
            SyncPreviewContent(forceRefresh: false);
        }

        bool stateChanged = nextTarget != _hoveredTarget ||
                            nextScrollHover != _hoveredScrollbar ||
                            nextHoveredIdx != _hoveredIndex ||
                            nextOnPin != _hoveredOnPin ||
                            nextOnDelete != _hoveredOnDelete ||
                            selectionChanged;

        if (stateChanged)
        {
            _hoveredTarget = nextTarget;
            if (_hoveredScrollbar != nextScrollHover)
            {
                _hoveredScrollbar = nextScrollHover;
                UpdateScrollbarGeometry();
            }

            _hoveredIndex = nextHoveredIdx;
            _hoveredOnPin = nextOnPin;
            _hoveredOnDelete = nextOnDelete;

            bool isInteractive = nextTarget != HitTarget.None || nextHoveredIdx >= 0;
            _surface.Cursor = isInteractive ? Cursors.Hand : Cursors.Default;

            UpdateHeaderToolTip(nextTarget);
            _surface.Invalidate();
        }
    }

    private void Surface_MouseLeave(object? sender, EventArgs e)
    {
        if (_isDraggingScrollbar)
            return;

        if (_hoveredTarget != HitTarget.None || _hoveredIndex != -1 || _hoveredScrollbar)
        {
            _hoveredTarget = HitTarget.None;
            _hoveredIndex = -1;
            _hoveredOnPin = false;
            _hoveredOnDelete = false;
            _hoveredScrollbar = false;
            UpdateScrollbarGeometry();
            _surface.Cursor = Cursors.Default;
            UpdateHeaderToolTip(HitTarget.None);
            _surface.Invalidate();
        }
    }

    private void Surface_MouseDown(object? sender, MouseEventArgs e)
    {
        Point pt = e.Location;

        if (e.Button == MouseButtons.Right)
        {
            if (_listViewportRect.Contains(pt) && HitTestListRow(pt, out int rightIdx, out _))
            {
                TogglePinAt(rightIdx);
            }
            return;
        }

        if (e.Button != MouseButtons.Left)
            return;

        if (!_scrollTrackRect.IsEmpty && _scrollTrackRect.Contains(pt))
        {
            if (_scrollThumbRect.Contains(pt))
            {
                _isDraggingScrollbar = true;
                _scrollDragStartY = pt.Y;
                _scrollDragStartOffset = _scrollOffset;
                _surface.Capture = true;
                UpdateScrollbarGeometry();
                _surface.Invalidate(_listViewportRect);
            }
            else
            {
                int page = Math.Max(Scale(120), _listViewportRect.Height - Scale(40));
                _scrollOffset = pt.Y < _scrollThumbRect.Top
                    ? Math.Max(0, _scrollOffset - page)
                    : Math.Min(MaxScrollOffset, _scrollOffset + page);
                UpdateScrollbarGeometry();
                _surface.Invalidate(_listViewportRect);
            }
            return;
        }

        HitTarget target = HitTestControls(pt);
        switch (target)
        {
            case HitTarget.SearchClear:
                _searchBox.Text = string.Empty;
                _searchBox.Focus();
                return;

            case HitTarget.Theme:
                CycleTheme();
                return;

            case HitTarget.ClearAll:
                ConfirmAndClearAll();
                return;

            case HitTarget.Close:
                HideAndReleasePreviewImage();
                return;

            case HitTarget.PreviewJson:
                if (_previewPrettyJson != null)
                {
                    _previewPrettyActive = !_previewPrettyActive;
                    SyncPreviewContent(forceRefresh: true);
                    _surface.Invalidate();
                }
                return;

            case HitTarget.PreviewMono:
                DisplayEntry? cur = GetSelectedEntry();
                if (cur != null && !cur.Item.IsImage)
                {
                    bool currentMono = _previewMonoOverride ?? cur.PreferMonospace;
                    _previewMonoOverride = !currentMono;
                    SyncPreviewContent(forceRefresh: true);
                    _surface.Invalidate();
                }
                return;

            case HitTarget.PreviewWrap:
                _previewWordWrap = !_previewWordWrap;
                SyncPreviewContent(forceRefresh: true);
                _surface.Invalidate();
                return;

            case HitTarget.PreviewSaveImage:
                SaveSelectedImageAs();
                return;

            case HitTarget.PreviewPin:
                if (_selectedIndex >= 0)
                {
                    TogglePinAt(_selectedIndex);
                }
                return;

            case HitTarget.PreviewExpand:
                if (_selectedIndex >= 0)
                {
                    OpenExpandedDialog(_selectedIndex);
                }
                return;

            case HitTarget.PreviewCopy:
                if (_selectedIndex >= 0)
                {
                    SelectAndCopyIndex(_selectedIndex);
                }
                return;
        }

        if (_headerRect.Contains(pt) && pt.X < _headerDividerRect.Left)
        {
            _searchBox.Focus();
            return;
        }

        if (_listViewportRect.Contains(pt) && HitTestListRow(pt, out int idx, out Rectangle rowRect))
        {
            GetRowActionRects(rowRect, out Rectangle pinRect, out Rectangle delRect);
            if (pinRect.Contains(pt))
            {
                TogglePinAt(idx);
            }
            else if (delRect.Contains(pt))
            {
                DeleteFilteredItemAt(idx);
            }
            else if ((ModifierKeys & Keys.Control) == Keys.Control)
            {
                OpenExpandedDialog(idx);
            }
            else
            {
                SelectAndCopyIndex(idx);
            }
        }
    }

    private void Surface_MouseUp(object? sender, MouseEventArgs e)
    {
        if (_isDraggingScrollbar)
        {
            _isDraggingScrollbar = false;
            _surface.Capture = false;
            UpdateScrollbarGeometry();
            _surface.Invalidate(_listViewportRect);
        }
    }

    private void Surface_MouseWheel(object? sender, MouseEventArgs e)
    {
        if (MaxScrollOffset <= 0)
            return;

        Point pt = _surface.PointToClient(Cursor.Position);
        if (!_listViewportRect.Contains(pt))
            return;

        int step = Scale(38) * 3;
        int delta = e.Delta > 0 ? -step : step;
        int nextOffset = Math.Clamp(_scrollOffset + delta, 0, MaxScrollOffset);

        if (nextOffset != _scrollOffset)
        {
            _scrollOffset = nextOffset;
            UpdateScrollbarGeometry();

            if (HitTestListRow(pt, out int entryIdx, out Rectangle rowRect))
            {
                _hoveredIndex = entryIdx;
                GetRowActionRects(rowRect, out Rectangle pinRect, out Rectangle delRect);
                _hoveredOnPin = pinRect.Contains(pt);
                _hoveredOnDelete = delRect.Contains(pt);
            }
            else
            {
                _hoveredIndex = -1;
                _hoveredOnPin = false;
                _hoveredOnDelete = false;
            }

            _surface.Invalidate(_listViewportRect);
        }
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Escape)
        {
            if (_searchBox.TextLength > 0)
            {
                _searchBox.Text = string.Empty;
                _searchBox.Focus();
            }
            else
            {
                HideAndReleasePreviewImage();
            }
            return true;
        }

        if (keyData == (Keys.Control | Keys.F))
        {
            _searchBox.Focus();
            _searchBox.SelectAll();
            return true;
        }

        if (keyData == (Keys.Control | Keys.P))
        {
            if (_selectedIndex >= 0 && _selectedIndex < _filteredItems.Count)
            {
                TogglePinAt(_selectedIndex);
            }
            return true;
        }

        if (keyData == (Keys.Control | Keys.Enter))
        {
            if (_selectedIndex >= 0 && _selectedIndex < _filteredItems.Count)
            {
                OpenExpandedDialog(_selectedIndex);
            }
            return true;
        }

        if ((keyData & Keys.Modifiers) == Keys.Alt)
        {
            Keys baseKey = keyData & Keys.KeyCode;
            if (baseKey >= Keys.D1 && baseKey <= Keys.D9)
            {
                int target = (int)(baseKey - Keys.D1);
                if (target < _filteredItems.Count)
                {
                    SelectAndCopyIndex(target);
                }
                return true;
            }
        }

        bool previewFocused = _previewBox.Visible && _previewBox.Focused;

        if (keyData == Keys.Enter && !previewFocused)
        {
            if (_selectedIndex >= 0 && _selectedIndex < _filteredItems.Count)
            {
                SelectAndCopyIndex(_selectedIndex);
            }
            return true;
        }

        if (keyData == (Keys.Shift | Keys.Delete) ||
            (keyData == Keys.Delete && _searchBox.Focused && _searchBox.TextLength == 0))
        {
            if (_selectedIndex >= 0 && _selectedIndex < _filteredItems.Count)
            {
                DeleteFilteredItemAt(_selectedIndex);
                return true;
            }
        }

        if (!previewFocused && _filteredItems.Count > 0)
        {
            if (keyData == Keys.Down)
            {
                MoveSelection(1);
                return true;
            }

            if (keyData == Keys.Up)
            {
                MoveSelection(-1);
                return true;
            }

            if (keyData == Keys.PageDown)
            {
                MoveSelection(Math.Max(1, _listViewportRect.Height / Scale(38) - 1));
                return true;
            }

            if (keyData == Keys.PageUp)
            {
                MoveSelection(-Math.Max(1, _listViewportRect.Height / Scale(38) - 1));
                return true;
            }

            if (_searchBox.TextLength == 0 && keyData == Keys.Home)
            {
                MoveSelection(-_filteredItems.Count);
                return true;
            }

            if (_searchBox.TextLength == 0 && keyData == Keys.End)
            {
                MoveSelection(_filteredItems.Count);
                return true;
            }
        }

        return base.ProcessCmdKey(ref msg, keyData);
    }

    private void MoveSelection(int delta)
    {
        if (_filteredItems.Count == 0)
            return;

        int current = _selectedIndex < 0 ? 0 : _selectedIndex;
        int next = Math.Clamp(current + delta, 0, _filteredItems.Count - 1);

        _suppressHoverUntilMouseMove = true;
        _hoveredIndex = -1;
        _hoveredOnPin = false;
        _hoveredOnDelete = false;

        if (next != _selectedIndex)
        {
            _selectedIndex = next;
            EnsureSelectedVisible();
            SyncPreviewContent(forceRefresh: false);
            _surface.Invalidate();
        }
        else
        {
            EnsureSelectedVisible();
            _surface.Invalidate(_listViewportRect);
        }
    }

    private HitTarget HitTestControls(Point pt)
    {
        if (_searchBox.TextLength > 0 && _searchClearRect.Contains(pt))
            return HitTarget.SearchClear;
        if (_btnThemeRect.Contains(pt))
            return HitTarget.Theme;
        if (_allItems.Count > 0 && _btnClearRect.Contains(pt))
            return HitTarget.ClearAll;
        if (_btnCloseRect.Contains(pt))
            return HitTarget.Close;

        if (!_scrollTrackRect.IsEmpty && _scrollTrackRect.Contains(pt))
            return HitTarget.Scrollbar;

        if (GetSelectedEntry() != null)
        {
            if (!_btnSaveImageRect.IsEmpty && _btnSaveImageRect.Contains(pt))
                return HitTarget.PreviewSaveImage;
            if (!_btnJsonRect.IsEmpty && _btnJsonRect.Contains(pt))
                return HitTarget.PreviewJson;
            if (!_btnMonoRect.IsEmpty && _btnMonoRect.Contains(pt))
                return HitTarget.PreviewMono;
            if (!_btnWrapRect.IsEmpty && _btnWrapRect.Contains(pt))
                return HitTarget.PreviewWrap;
            if (_btnPreviewPinRect.Contains(pt))
                return HitTarget.PreviewPin;
            if (_btnPreviewExpandRect.Contains(pt))
                return HitTarget.PreviewExpand;
            if (_btnPreviewCopyRect.Contains(pt))
                return HitTarget.PreviewCopy;
        }

        return HitTarget.None;
    }

    private bool HitTestListRow(Point pt, out int entryIndex, out Rectangle rowRect)
    {
        entryIndex = -1;
        rowRect = Rectangle.Empty;

        int insetL = Scale(8);
        int insetR = MaxScrollOffset > 0 ? Scale(12) : Scale(8);
        int rowWidth = Math.Max(Scale(80), _listViewportRect.Width - insetL - insetR);

        if (pt.X < insetL || pt.X > insetL + rowWidth)
            return false;

        int virtualY = pt.Y - _listViewportRect.Top + _scrollOffset;
        for (int i = 0; i < _visualRows.Count; i++)
        {
            ListVisualRow row = _visualRows[i];
            if (row.Kind != ListRowKind.Entry)
                continue;

            if (virtualY >= row.Y && virtualY < row.Y + row.Height)
            {
                entryIndex = row.EntryIndex;
                rowRect = new Rectangle(insetL, _listViewportRect.Top + row.Y - _scrollOffset, rowWidth, row.Height);
                return true;
            }
        }

        return false;
    }

    private void GetRowActionRects(Rectangle rowRect, out Rectangle pinRect, out Rectangle delRect)
    {
        int size = Scale(22);
        int y = rowRect.Top + (rowRect.Height - size) / 2;
        delRect = new Rectangle(rowRect.Right - Scale(8) - size, y, size, size);
        pinRect = new Rectangle(delRect.Left - Scale(4) - size, y, size, size);
    }

    private void UpdateHeaderToolTip(HitTarget target)
    {
        string tip = target switch
        {
            HitTarget.Theme => $"Theme: {_store.Settings.Theme} (click to switch)",
            HitTarget.ClearAll => _store.UnpinnedCount > 0 ? "Clear unpinned history" : "Clear pinned history",
            HitTarget.Close => "Close (Esc)",
            HitTarget.SearchClear => "Clear search",
            HitTarget.PreviewSaveImage => "Save PNG...",
            _ => string.Empty
        };

        if (!string.Equals(tip, _lastToolTipText, StringComparison.Ordinal))
        {
            _lastToolTipText = tip;
            _toolTip.SetToolTip(_surface, tip);
        }
    }

    private void ShowTransientStatus(string message)
    {
        _transientStatus = message;
        _statusTimer.Stop();
        _statusTimer.Start();
        _surface.Invalidate(_footerRect);
    }

    private void CycleTheme()
    {
        AppThemeMode nextTheme = _store.Settings.Theme switch
        {
            AppThemeMode.System => AppThemeMode.Dark,
            AppThemeMode.Dark => AppThemeMode.Light,
            _ => AppThemeMode.System
        };
        _store.SetTheme(nextTheme);
        RefreshTheme();

        string label = nextTheme switch
        {
            AppThemeMode.Dark => "Theme: Dark",
            AppThemeMode.Light => "Theme: Light",
            _ => "Theme: Auto"
        };
        ShowTransientStatus(label);
    }

    private void TogglePinAt(int index)
    {
        if (index < 0 || index >= _filteredItems.Count)
            return;

        HistoryItem target = _filteredItems[index].Item.Clone();
        bool nowPinned = _store.TogglePin(target);

        int newIdx = _filteredItems.FindIndex(x => x.Item.MatchesIdentity(target));
        if (newIdx >= 0)
        {
            _selectedIndex = newIdx;
            EnsureSelectedVisible();
            SyncPreviewContent(forceRefresh: false);
        }

        ShowTransientStatus(nowPinned ? "Pinned to top" : "Unpinned");
        _surface.Invalidate();
    }

    private void DeleteFilteredItemAt(int index)
    {
        if (index < 0 || index >= _filteredItems.Count)
            return;

        HistoryItem target = _filteredItems[index].Item;
        if (_store.RemoveItem(target))
        {
            ShowTransientStatus("Removed from history");
        }
    }

    private void SaveSelectedImageAs()
    {
        DisplayEntry? active = GetSelectedEntry();
        if (active == null || !active.Item.IsImage)
            return;

        string? srcPath = _store.GetImagePath(active.Item);
        if (string.IsNullOrEmpty(srcPath) || !File.Exists(srcPath))
            return;

        _suppressAutoClose = true;
        try
        {
            using var sfd = new SaveFileDialog
            {
                Title = "Save Image",
                Filter = "PNG Image (*.png)|*.png",
                DefaultExt = "png",
                FileName = $"CronoCopy_{active.Item.CopiedAtUtc.ToLocalTime():yyyyMMdd_HHmmss}.png"
            };

            if (sfd.ShowDialog(this) == DialogResult.OK)
            {
                File.Copy(srcPath, sfd.FileName, overwrite: true);
                ShowTransientStatus("Image saved");
            }
        }
        catch
        {
            ShowTransientStatus("Could not save image");
        }
        finally
        {
            _suppressAutoClose = false;
            if (Visible)
            {
                Activate();
                _searchBox.Focus();
            }
        }
    }

    private void OpenExpandedDialog(int index)
    {
        if (index < 0 || index >= _filteredItems.Count)
            return;

        DisplayEntry entry = _filteredItems[index];
        HistoryItem itemCopy = entry.Item.Clone();
        _selectedIndex = index;
        SyncPreviewContent(forceRefresh: false);
        _surface.Invalidate();

        _suppressAutoClose = true;
        bool copyRequested = false;
        try
        {
            if (itemCopy.IsImage)
            {
                string? imagePath = _store.GetImagePath(itemCopy);
                if (!string.IsNullOrEmpty(imagePath) && File.Exists(imagePath))
                {
                    using var imgDlg = new FullImageDialogForm(
                        itemCopy,
                        imagePath,
                        entry.OriginalRank,
                        _palette,
                        _currentScreen,
                        () => _store.TogglePin(itemCopy));
                    imgDlg.ShowDialog(this);
                    copyRequested = imgDlg.CopyRequested;
                }
            }
            else
            {
                using var txtDlg = new FullTextDialogForm(
                    itemCopy,
                    entry.OriginalRank,
                    _palette,
                    _currentScreen,
                    () => _store.TogglePin(itemCopy));
                txtDlg.ShowDialog(this);
                copyRequested = txtDlg.CopyRequested;
            }
        }
        finally
        {
            _suppressAutoClose = false;
        }

        if (copyRequested)
        {
            HideAndReleasePreviewImage();
            _onSelectItem(itemCopy);
        }
        else if (Visible)
        {
            Activate();
            _searchBox.Focus();
        }
    }

    private void SelectAndCopyIndex(int index)
    {
        if (index < 0 || index >= _filteredItems.Count)
            return;

        HistoryItem item = _filteredItems[index].Item.Clone();
        HideAndReleasePreviewImage();
        _onSelectItem(item);
    }

    private void ConfirmAndClearAll()
    {
        int unpinned = _store.UnpinnedCount;
        int pinned = _store.PinnedCount;
        if (unpinned == 0 && pinned == 0)
            return;

        _suppressAutoClose = true;
        try
        {
            if (unpinned > 0)
            {
                string prompt = pinned > 0
                    ? $"Clear all {unpinned} unpinned items?\n\nYour {pinned} pinned {(pinned == 1 ? "item" : "items")} will remain pinned at the top."
                    : $"Clear all {unpinned} saved clipboard items?";

                DialogResult result = MessageBox.Show(
                    this,
                    prompt,
                    "Crono-Copy",
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Warning,
                    MessageBoxDefaultButton.Button2);

                if (result == DialogResult.Yes)
                {
                    _store.Clear(includePinned: false);
                    ShowTransientStatus("Cleared unpinned history");
                }
            }
            else
            {
                DialogResult result = MessageBox.Show(
                    this,
                    $"Only {pinned} pinned {(pinned == 1 ? "item" : "items")} remain.\nDo you want to unpin and delete all of them?",
                    "Crono-Copy",
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Warning,
                    MessageBoxDefaultButton.Button2);

                if (result == DialogResult.Yes)
                {
                    _store.Clear(includePinned: true);
                    ShowTransientStatus("Cleared all history");
                }
            }
        }
        finally
        {
            _suppressAutoClose = false;
            if (Visible)
            {
                Activate();
                _searchBox.Focus();
            }
        }
    }

    private static DisplayEntry BuildDisplayEntry(HistoryItem item, int rank, string query)
    {
        if (item.IsImage)
        {
            string label = item.ImageWidth > 0 && item.ImageHeight > 0
                ? $"Image  {item.ImageWidth} × {item.ImageHeight}"
                : "Image";

            return new DisplayEntry
            {
                Item = item,
                OriginalRank = rank,
                Kind = ContentKind.Image,
                RowTitle = label,
                SearchDisplayTitle = label,
                LineCount = 1,
                PreferMonospace = false
            };
        }

        string raw = item.Text;
        int lineCount = 1;
        for (int i = 0; i < raw.Length; i++)
        {
            if (raw[i] == '\n')
                lineCount++;
        }

        string rowTitle = ExtractSmartRowTitle(raw);
        string searchDisplayTitle = rowTitle;

        if (query.Length > 0)
        {
            int titleMatchIdx = rowTitle.IndexOf(query, StringComparison.OrdinalIgnoreCase);
            if (titleMatchIdx < 0 || titleMatchIdx > 24)
            {
                string? matchExcerpt = ExtractSearchMatchExcerpt(raw, query);
                if (!string.IsNullOrEmpty(matchExcerpt))
                {
                    searchDisplayTitle = matchExcerpt;
                }
            }
        }

        string trimmed = raw.Trim();
        ContentKind kind = ClassifyTextContent(
            raw,
            trimmed,
            lineCount,
            out Color? hexColor,
            out string? normalizedHex,
            out string? customTag);

        bool preferMono = kind is
            ContentKind.Json or
            ContentKind.Code or
            ContentKind.Sql or
            ContentKind.Command or
            ContentKind.Markup or
            ContentKind.Path or
            ContentKind.KeyId or
            ContentKind.Network or
            ContentKind.Url or
            ContentKind.Email or
            ContentKind.Color;

        return new DisplayEntry
        {
            Item = item,
            OriginalRank = rank,
            Kind = kind,
            RowTitle = rowTitle,
            SearchDisplayTitle = searchDisplayTitle,
            LineCount = lineCount,
            PreferMonospace = preferMono,
            CustomTypeTag = customTag,
            HexColor = hexColor,
            NormalizedHex = normalizedHex
        };
    }

    private static readonly HashSet<string> CommonCliTools = new(StringComparer.OrdinalIgnoreCase)
    {
        "git", "dotnet", "npm", "npx", "yarn", "pnpm", "bun", "node",
        "python", "python3", "py", "pip", "pip3", "uv", "cargo", "rustc", "go",
        "docker", "docker-compose", "kubectl", "helm", "terraform",
        "winget", "choco", "scoop", "brew", "apt", "apt-get", "pacman",
        "curl", "wget", "ssh", "scp", "rsync", "ffmpeg", "magick",
        "gh", "az", "gcloud", "aws", "pwsh", "powershell", "cmd",
        "cd", "ls", "dir", "mkdir", "rm", "cp", "mv", "cat", "grep", "rg", "find",
        "chmod", "chown", "sudo", "kill", "taskkill", "netstat", "ping", "ipconfig",
        "tracert", "nslookup", "code", "wsl", "adb", "sqlite3", "psql", "mysql"
    };

    private static ContentKind ClassifyTextContent(
        string raw,
        string trimmed,
        int lineCount,
        out Color? hexColor,
        out string? normalizedHex,
        out string? customTag)
    {
        hexColor = null;
        normalizedHex = null;
        customTag = null;

        // 1. Color (#HEX or rgb/rgba)
        hexColor = TryParseColor(trimmed, out normalizedHex);
        if (hexColor.HasValue)
            return ContentKind.Color;

        // 2. URL (http/https/ftp/www)
        if (IsUrl(trimmed, lineCount))
            return ContentKind.Url;

        // 3. Email address
        if (IsEmail(trimmed, lineCount))
            return ContentKind.Email;

        // 4. Network host / IPv4 / localhost:port / MAC
        if (IsNetworkAddress(trimmed, lineCount))
            return ContentKind.Network;

        // 5. Key / Token / UUID / JWT / Hex Hash
        if (IsKeyOrToken(trimmed, lineCount))
            return ContentKind.KeyId;

        // 6. File or directory path (Windows / UNC / Env / Unix)
        if (LooksLikePath(trimmed, lineCount))
            return ContentKind.Path;

        // 7. Valid JSON object / array
        if (LooksLikeJson(trimmed))
            return ContentKind.Json;

        // 8. HTML / XML / SVG markup
        if (LooksLikeMarkup(trimmed, out string? markupTag))
        {
            customTag = markupTag;
            return ContentKind.Markup;
        }

        // 9. SQL queries & DDL
        if (LooksLikeSql(trimmed))
            return ContentKind.Sql;

        // 10. Shell / CLI commands
        if (LooksLikeCommand(trimmed, lineCount))
            return ContentKind.Command;

        // 11. Programming code
        if (LooksLikeStructuredOrCode(raw))
            return ContentKind.Code;

        // 12. Multi-line notes vs single-line plain text
        return lineCount > 1 ? ContentKind.MultiLine : ContentKind.Text;
    }

    private static bool IsUrl(string trimmed, int lineCount)
    {
        if (lineCount != 1 || trimmed.Length < 8 || ContainsWhitespace(trimmed))
            return false;

        if (trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
            trimmed.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            trimmed.StartsWith("ftp://", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return trimmed.StartsWith("www.", StringComparison.OrdinalIgnoreCase) &&
               trimmed.IndexOf('.', 4) > 4;
    }

    private static bool IsEmail(string trimmed, int lineCount)
    {
        if (lineCount != 1 || trimmed.Length < 5 || trimmed.Length > 254 || ContainsWhitespace(trimmed))
            return false;

        string candidate = trimmed.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase)
            ? trimmed[7..]
            : trimmed;

        int at = candidate.IndexOf('@');
        if (at <= 0 || at != candidate.LastIndexOf('@') || at >= candidate.Length - 3)
            return false;

        string domain = candidate[(at + 1)..];
        int dot = domain.LastIndexOf('.');
        return dot > 0 && dot < domain.Length - 2 && !domain.StartsWith('.') && !domain.Contains("..");
    }

    private static bool IsNetworkAddress(string trimmed, int lineCount)
    {
        if (lineCount != 1 || trimmed.Length < 7 || trimmed.Length > 80 || ContainsWhitespace(trimmed))
            return false;

        // localhost or localhost:port
        if (trimmed.StartsWith("localhost", StringComparison.OrdinalIgnoreCase) &&
            (trimmed.Length == 9 || trimmed[9] == ':' || trimmed[9] == '/'))
        {
            return true;
        }

        // MAC address (AA:BB:CC:DD:EE:FF or AA-BB-CC-DD-EE-FF)
        if (trimmed.Length == 17 && (trimmed[2] == ':' || trimmed[2] == '-'))
        {
            char sep = trimmed[2];
            bool isMac = true;
            for (int i = 0; i < 17; i++)
            {
                if ((i + 1) % 3 == 0)
                {
                    if (trimmed[i] != sep) { isMac = false; break; }
                }
                else if (!Uri.IsHexDigit(trimmed[i]))
                {
                    isMac = false;
                    break;
                }
            }
            if (isMac)
                return true;
        }

        // IPv4 with optional :port or /cidr
        string hostPart = trimmed;
        int sepIdx = hostPart.IndexOfAny(new[] { ':', '/' });
        if (sepIdx > 0)
        {
            string tail = hostPart[(sepIdx + 1)..];
            if (tail.Length == 0 || !int.TryParse(tail, NumberStyles.None, CultureInfo.InvariantCulture, out _))
                return false;
            hostPart = hostPart[..sepIdx];
        }

        string[] octets = hostPart.Split('.');
        if (octets.Length != 4)
            return false;

        for (int i = 0; i < 4; i++)
        {
            if (octets[i].Length == 0 || octets[i].Length > 3 ||
                !int.TryParse(octets[i], NumberStyles.None, CultureInfo.InvariantCulture, out int val) ||
                val > 255)
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsKeyOrToken(string trimmed, int lineCount)
    {
        if (lineCount != 1 || trimmed.Length < 16)
            return false;

        string candidate = trimmed.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)
            ? trimmed[7..].Trim()
            : trimmed;

        if (ContainsWhitespace(candidate))
            return false;

        // Standard GUID / UUID
        if (Guid.TryParseExact(candidate, "D", out _) ||
            Guid.TryParseExact(candidate, "B", out _) ||
            Guid.TryParseExact(candidate, "P", out _))
        {
            return true;
        }

        // JWT (header.payload.signature starting with eyJ)
        if (candidate.StartsWith("eyJ", StringComparison.Ordinal) && candidate.Length >= 36)
        {
            int firstDot = candidate.IndexOf('.');
            int secondDot = firstDot > 4 ? candidate.IndexOf('.', firstDot + 1) : -1;
            if (secondDot > firstDot + 4 && secondDot < candidate.Length - 4)
                return true;
        }

        // Well-known API key prefixes
        if (candidate.StartsWith("sk-", StringComparison.Ordinal) ||
            candidate.StartsWith("sk_", StringComparison.Ordinal) ||
            candidate.StartsWith("pk_", StringComparison.Ordinal) ||
            candidate.StartsWith("ghp_", StringComparison.Ordinal) ||
            candidate.StartsWith("gho_", StringComparison.Ordinal) ||
            candidate.StartsWith("ghs_", StringComparison.Ordinal) ||
            candidate.StartsWith("github_pat_", StringComparison.Ordinal) ||
            candidate.StartsWith("AIza", StringComparison.Ordinal) ||
            candidate.StartsWith("AKIA", StringComparison.Ordinal) ||
            candidate.StartsWith("xoxb-", StringComparison.Ordinal) ||
            candidate.StartsWith("xoxp-", StringComparison.Ordinal) ||
            candidate.StartsWith("glpat-", StringComparison.Ordinal) ||
            candidate.StartsWith("npm_", StringComparison.Ordinal))
        {
            return true;
        }

        // MD5 (32), SHA-1 (40), SHA-256 (64) hex digests
        if (candidate.Length is 32 or 40 or 64)
        {
            for (int i = 0; i < candidate.Length; i++)
            {
                if (!Uri.IsHexDigit(candidate[i]))
                    return false;
            }
            return true;
        }

        return false;
    }

    private static bool LooksLikePath(string trimmed, int lineCount)
    {
        if (lineCount != 1 || trimmed.Length < 3 || trimmed.Length > 320)
            return false;

        string p = trimmed.Length >= 2 &&
                   ((trimmed[0] == '"' && trimmed[^1] == '"') || (trimmed[0] == '\'' && trimmed[^1] == '\''))
            ? trimmed[1..^1]
            : trimmed;

        if (p.Length < 3)
            return false;

        // Windows drive path (C:\... or C:/...)
        if (char.IsLetter(p[0]) && p[1] == ':' && (p[2] == '\\' || p[2] == '/'))
            return true;

        // UNC share path (\\server\share)
        if (p.StartsWith(@"\\", StringComparison.Ordinal) && p.Length > 4 && !ContainsWhitespace(p[2..Math.Min(p.Length, 12)]))
            return true;

        // Windows env-var path (%LocalAppData%\...)
        if (p[0] == '%' && p.IndexOf('%', 1) is > 1 and < 36)
        {
            int endEnv = p.IndexOf('%', 1);
            if (endEnv + 1 < p.Length && (p[endEnv + 1] == '\\' || p[endEnv + 1] == '/'))
                return true;
        }

        // Unix / home path (/etc/..., ~/...)
        if ((p.StartsWith("~/", StringComparison.Ordinal) || p[0] == '/') &&
            !ContainsWhitespace(p) &&
            p.Length >= 4 &&
            p.IndexOf('/', 1) > 1)
        {
            return true;
        }

        return false;
    }

    private static bool LooksLikeMarkup(string trimmed, out string? tag)
    {
        tag = null;
        if (trimmed.Length < 4 || trimmed[0] != '<' || trimmed[^1] != '>')
            return false;

        if (trimmed.StartsWith("<?xml", StringComparison.OrdinalIgnoreCase) ||
            trimmed.StartsWith("<Project", StringComparison.Ordinal) ||
            trimmed.StartsWith("<configuration", StringComparison.OrdinalIgnoreCase))
        {
            tag = "XML";
            return true;
        }

        if (trimmed.StartsWith("<svg", StringComparison.OrdinalIgnoreCase))
        {
            tag = "SVG";
            return true;
        }

        if (trimmed.StartsWith("<!DOCTYPE", StringComparison.OrdinalIgnoreCase) ||
            trimmed.StartsWith("<!--", StringComparison.Ordinal))
        {
            tag = "HTML";
            return true;
        }

        // Validate opening tag name right after '<' (or '</')
        int i = trimmed[1] == '/' ? 2 : 1;
        if (i < trimmed.Length && char.IsLetter(trimmed[i]))
        {
            tag = "HTML";
            return true;
        }

        return false;
    }

    private static bool LooksLikeSql(string trimmed)
    {
        if (trimmed.Length < 10)
            return false;

        return trimmed.StartsWith("SELECT ", StringComparison.OrdinalIgnoreCase) ||
               trimmed.StartsWith("INSERT INTO ", StringComparison.OrdinalIgnoreCase) ||
               trimmed.StartsWith("UPDATE ", StringComparison.OrdinalIgnoreCase) ||
               trimmed.StartsWith("DELETE FROM ", StringComparison.OrdinalIgnoreCase) ||
               trimmed.StartsWith("CREATE TABLE ", StringComparison.OrdinalIgnoreCase) ||
               trimmed.StartsWith("CREATE OR REPLACE ", StringComparison.OrdinalIgnoreCase) ||
               trimmed.StartsWith("ALTER TABLE ", StringComparison.OrdinalIgnoreCase) ||
               trimmed.StartsWith("DROP TABLE ", StringComparison.OrdinalIgnoreCase) ||
               trimmed.StartsWith("TRUNCATE TABLE ", StringComparison.OrdinalIgnoreCase) ||
               trimmed.StartsWith("MERGE INTO ", StringComparison.OrdinalIgnoreCase) ||
               (trimmed.StartsWith("WITH ", StringComparison.OrdinalIgnoreCase) &&
                trimmed.Contains("SELECT ", StringComparison.OrdinalIgnoreCase));
    }

    private static bool LooksLikeCommand(string trimmed, int lineCount)
    {
        if (lineCount > 4 || trimmed.Length < 4)
            return false;

        string candidate = trimmed;
        if (candidate.StartsWith("$ ", StringComparison.Ordinal) ||
            candidate.StartsWith("> ", StringComparison.Ordinal))
        {
            candidate = candidate[2..].TrimStart();
        }

        if (candidate.Length == 0)
            return false;

        int endToken = 0;
        while (endToken < candidate.Length && !char.IsWhiteSpace(candidate[endToken]))
            endToken++;

        if (endToken == 0)
            return false;

        string firstToken = candidate[..endToken];
        if (firstToken.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            firstToken = firstToken[..^4];
        }

        if (!CommonCliTools.Contains(firstToken))
            return false;

        // Avoid flagging bare single English words like "go" or "find" or "code" without arguments/flags
        if (endToken >= candidate.Length)
            return firstToken.Equals("ipconfig", StringComparison.OrdinalIgnoreCase) ||
                   firstToken.Equals("netstat", StringComparison.OrdinalIgnoreCase) ||
                   firstToken.Equals("ls", StringComparison.OrdinalIgnoreCase) ||
                   firstToken.Equals("dir", StringComparison.OrdinalIgnoreCase);

        string rest = candidate[endToken..].TrimStart();
        // If it's a common English verb ("find", "go", "code", "cat", "kill"), require flags/paths/subcommands
        if (firstToken.Equals("find", StringComparison.OrdinalIgnoreCase) ||
            firstToken.Equals("go", StringComparison.OrdinalIgnoreCase) ||
            firstToken.Equals("code", StringComparison.OrdinalIgnoreCase) ||
            firstToken.Equals("cat", StringComparison.OrdinalIgnoreCase) ||
            firstToken.Equals("kill", StringComparison.OrdinalIgnoreCase))
        {
            return rest.StartsWith('-') ||
                   rest.StartsWith('.') ||
                   rest.StartsWith('/') ||
                   rest.StartsWith("run ", StringComparison.OrdinalIgnoreCase) ||
                   rest.StartsWith("build", StringComparison.OrdinalIgnoreCase) ||
                   rest.StartsWith("test", StringComparison.OrdinalIgnoreCase) ||
                   rest.StartsWith("mod ", StringComparison.OrdinalIgnoreCase) ||
                   rest.StartsWith("get ", StringComparison.OrdinalIgnoreCase);
        }

        return true;
    }

    private static bool ContainsWhitespace(string s)
    {
        for (int i = 0; i < s.Length; i++)
        {
            if (char.IsWhiteSpace(s[i]))
                return true;
        }
        return false;
    }

    private static string ExtractSmartRowTitle(string raw)
    {
        const int maxLen = 140;
        var sb = new StringBuilder(96);
        int i = 0;
        int len = raw.Length;

        string? firstLine = ReadNextNonEmptyLine(raw, ref i, maxLen);
        if (firstLine == null)
            return raw.Trim();

        sb.Append(firstLine);

        if (CountAlphanumeric(firstLine) < 3 && i < len)
        {
            string? secondLine = ReadNextNonEmptyLine(raw, ref i, maxLen - sb.Length);
            if (!string.IsNullOrEmpty(secondLine))
            {
                sb.Append(' ');
                sb.Append(secondLine);
            }
        }

        string result = sb.ToString();
        return result.Length > maxLen ? result[..maxLen] : result;
    }

    private static string? ReadNextNonEmptyLine(string raw, ref int index, int maxChars)
    {
        int len = raw.Length;
        while (index < len)
        {
            int lineStart = index;
            while (index < len && raw[index] != '\n' && raw[index] != '\r')
                index++;

            int lineEnd = index;
            if (index < len && raw[index] == '\r') index++;
            if (index < len && raw[index] == '\n') index++;

            string collapsed = CollapseHorizontalWhitespace(raw, lineStart, lineEnd, maxChars);
            if (collapsed.Length > 0)
                return collapsed;
        }

        return null;
    }

    private static string CollapseHorizontalWhitespace(string src, int start, int end, int maxChars)
    {
        var sb = new StringBuilder(Math.Min(maxChars, end - start));
        bool lastWasSpace = true;

        for (int i = start; i < end && sb.Length < maxChars; i++)
        {
            char c = src[i];
            if (char.IsWhiteSpace(c))
            {
                if (!lastWasSpace)
                {
                    sb.Append(' ');
                    lastWasSpace = true;
                }
            }
            else
            {
                sb.Append(c);
                lastWasSpace = false;
            }
        }

        return sb.ToString().Trim();
    }

    private static string? ExtractSearchMatchExcerpt(string raw, string query)
    {
        int idx = raw.IndexOf(query, StringComparison.OrdinalIgnoreCase);
        if (idx < 0)
            return null;

        int lineStart = idx;
        while (lineStart > 0 && raw[lineStart - 1] != '\n' && raw[lineStart - 1] != '\r')
            lineStart--;

        int lineEnd = idx + query.Length;
        while (lineEnd < raw.Length && raw[lineEnd] != '\n' && raw[lineEnd] != '\r')
            lineEnd++;

        string line = CollapseHorizontalWhitespace(raw, lineStart, lineEnd, 200);
        if (line.Length == 0)
            return null;

        int matchInLine = line.IndexOf(query, StringComparison.OrdinalIgnoreCase);
        if (matchInLine > 24)
        {
            int sliceStart = Math.Max(0, matchInLine - 14);
            return "… " + line[sliceStart..];
        }

        return lineStart > 0 ? "… " + line : line;
    }

    private static int CountAlphanumeric(string text)
    {
        int count = 0;
        for (int i = 0; i < text.Length; i++)
        {
            if (char.IsLetterOrDigit(text[i]))
            {
                count++;
                if (count >= 3)
                    return count;
            }
        }
        return count;
    }

    private static bool LooksLikeJson(string trimmed)
    {
        if (trimmed.Length < 2)
            return false;

        bool wrapped = (trimmed[0] == '{' && trimmed[^1] == '}') ||
                       (trimmed[0] == '[' && trimmed[^1] == ']');
        if (!wrapped)
            return false;

        if (trimmed.Length > JsonDetectMaxChars)
            return true;

        try
        {
            using JsonDocument _ = JsonDocument.Parse(trimmed);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static bool LooksLikeStructuredOrCode(string text)
    {
        string trimmed = text.TrimStart();
        if (trimmed.StartsWith('{') || trimmed.StartsWith('['))
            return true;

        return text.Contains('\t') ||
               text.Contains("();") ||
               text.Contains(" => ") ||
               text.Contains("===") ||
               text.Contains("!==") ||
               text.Contains("function ") ||
               text.Contains("public ") ||
               text.Contains("private ") ||
               text.Contains("class ") ||
               text.Contains("interface ") ||
               text.Contains("namespace ") ||
               text.Contains("const ") ||
               text.Contains("import ") ||
               text.Contains("export ") ||
               text.Contains("def ") ||
               text.Contains("return ");
    }

    private static string? TryFormatJson(string raw)
    {
        if (raw.Length > JsonDetectMaxChars)
            return null;

        string trimmed = raw.Trim();
        if (trimmed.Length < 2)
            return null;

        bool maybeObj = trimmed[0] == '{' && trimmed[^1] == '}';
        bool maybeArr = trimmed[0] == '[' && trimmed[^1] == ']';
        if (!maybeObj && !maybeArr)
            return null;

        try
        {
            using JsonDocument doc = JsonDocument.Parse(trimmed);
            return JsonSerializer.Serialize(doc.RootElement, new JsonSerializerOptions
            {
                WriteIndented = true
            });
        }
        catch
        {
            return null;
        }
    }

    private static Color? TryParseColor(string text, out string? normalizedHex)
    {
        normalizedHex = null;
        if (string.IsNullOrEmpty(text) || text.Contains('\n'))
            return null;

        string token = text.Trim().TrimEnd(';');

        // rgb(r, g, b) or rgba(r, g, b, a)
        if ((token.StartsWith("rgb(", StringComparison.OrdinalIgnoreCase) ||
             token.StartsWith("rgba(", StringComparison.OrdinalIgnoreCase)) &&
            token.EndsWith(')'))
        {
            int open = token.IndexOf('(');
            string inner = token[(open + 1)..^1];
            string[] parts = inner.Split(',', StringSplitOptions.TrimEntries);
            if (parts.Length is 3 or 4 &&
                int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int r) &&
                int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int g) &&
                int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out int b) &&
                r is >= 0 and <= 255 && g is >= 0 and <= 255 && b is >= 0 and <= 255)
            {
                normalizedHex = $"#{r:X2}{g:X2}{b:X2}";
                return Color.FromArgb(r, g, b);
            }
            return null;
        }

        if (token[0] != '#')
            return null;

        token = token.TrimEnd(',', ')');
        if (ContainsWhitespace(token))
            return null;

        if ((token.Length == 7 || token.Length == 9) &&
            int.TryParse(token.AsSpan(1, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int hr) &&
            int.TryParse(token.AsSpan(3, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int hg) &&
            int.TryParse(token.AsSpan(5, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int hb))
        {
            normalizedHex = $"#{hr:X2}{hg:X2}{hb:X2}";
            return Color.FromArgb(hr, hg, hb);
        }

        if (token.Length == 4 &&
            int.TryParse(token.AsSpan(1, 1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int r4) &&
            int.TryParse(token.AsSpan(2, 1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int g4) &&
            int.TryParse(token.AsSpan(3, 1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int b4))
        {
            int rr = r4 * 17;
            int gg = g4 * 17;
            int bb = b4 * 17;
            normalizedHex = $"#{rr:X2}{gg:X2}{bb:X2}";
            return Color.FromArgb(rr, gg, bb);
        }

        return null;
    }

    private static string FormatRelativeAge(DateTime utcTime)
    {
        TimeSpan diff = DateTime.UtcNow - utcTime;
        if (diff.TotalSeconds < 45)
            return "now";
        if (diff.TotalMinutes < 60)
            return $"{Math.Max(1, (int)diff.TotalMinutes)}m";
        if (diff.TotalHours < 24)
            return $"{Math.Max(1, (int)diff.TotalHours)}h";
        if (diff.TotalDays < 30)
            return $"{Math.Max(1, (int)diff.TotalDays)}d";
        return utcTime.ToLocalTime().ToString("MM/dd", CultureInfo.InvariantCulture);
    }

    private static string FormatPreviewTime(DateTime utcTime)
    {
        DateTime local = utcTime.ToLocalTime();
        TimeSpan diff = DateTime.UtcNow - utcTime;
        if (diff.TotalSeconds < 45)
            return "Just now";
        if (diff.TotalMinutes < 60)
            return $"{Math.Max(1, (int)diff.TotalMinutes)}m ago";
        if (local.Date == DateTime.Now.Date)
            return $"Today {local:HH:mm}";
        return local.ToString("MMM d, HH:mm", CultureInfo.InvariantCulture);
    }

    private static string FormatFileSize(long bytes)
    {
        if (bytes < 1024)
            return $"{bytes} B";
        if (bytes < 1024 * 1024)
            return $"{bytes / 1024.0:0.#} KB";
        return $"{bytes / (1024.0 * 1024.0):0.##} MB";
    }

    private void ApplyThemeColors()
    {
        BackColor = _palette.WindowBack;

        if (_searchBox != null)
        {
            _searchBox.BackColor = _palette.HeaderBack;
            _searchBox.ForeColor = _palette.TextPrimary;
        }

        if (_previewBox != null)
        {
            _previewBox.BackColor = _palette.PreviewBack;
            _previewBox.ForeColor = _palette.TextPrimary;
        }
    }

    private void ApplyDwmAttributes()
    {
        if (!IsHandleCreated)
            return;

        try
        {
            int cornerPref = DWMWCP_ROUND;
            _ = DwmSetWindowAttribute(Handle, DWMWA_WINDOW_CORNER_PREFERENCE, ref cornerPref, sizeof(int));

            int darkPref = _palette.IsDark ? 1 : 0;
            _ = DwmSetWindowAttribute(Handle, DWMWA_USE_IMMERSIVE_DARK_MODE, ref darkPref, sizeof(int));

            int borderColor = _palette.WindowBorderColorRef;
            _hasNativeDwmBorder = DwmSetWindowAttribute(Handle, DWMWA_BORDER_COLOR, ref borderColor, sizeof(int)) == 0;
        }
        catch
        {
            _hasNativeDwmBorder = false;
        }
    }

    private void ApplySearchCueBanner()
    {
        if (_searchBox == null || !_searchBox.IsHandleCreated)
            return;

        try
        {
            _ = SendMessage(_searchBox.Handle, EM_SETCUEBANNER, (IntPtr)1, "Search clipboard...");
        }
        catch
        {
            // Ignore fallback
        }
    }

    private void ApplyPreviewScrollbarTheme()
    {
        if (_previewBox == null || !_previewBox.IsHandleCreated)
            return;

        try
        {
            _ = SetWindowTheme(_previewBox.Handle, _palette.IsDark ? "DarkMode_Explorer" : "Explorer", null);
        }
        catch
        {
            // Ignore on unsupported Windows versions
        }
    }

    private void RebuildFonts()
    {
        DisposeFonts();

        _searchFont = new Font("Segoe UI", 10.5f, FontStyle.Regular, GraphicsUnit.Point);
        _sectionFont = new Font("Segoe UI Semibold", 7.5f, FontStyle.Regular, GraphicsUnit.Point);
        _rowFont = new Font("Segoe UI", 9.25f, FontStyle.Regular, GraphicsUnit.Point);
        _rowMatchFont = new Font("Segoe UI Semibold", 9.25f, FontStyle.Regular, GraphicsUnit.Point);
        _ageFont = new Font("Segoe UI", 7.75f, FontStyle.Regular, GraphicsUnit.Point);
        _metaFont = new Font("Segoe UI", 8.25f, FontStyle.Regular, GraphicsUnit.Point);
        _tagFont = new Font("Segoe UI Semibold", 7.5f, FontStyle.Regular, GraphicsUnit.Point);
        _footerFont = new Font("Segoe UI", 8.0f, FontStyle.Regular, GraphicsUnit.Point);
        _buttonFont = new Font("Segoe UI Semibold", 8.25f, FontStyle.Regular, GraphicsUnit.Point);
        _previewSansFont = new Font("Segoe UI", 10.0f, FontStyle.Regular, GraphicsUnit.Point);
        _previewMonoFont = new Font("Consolas", 9.5f, FontStyle.Regular, GraphicsUnit.Point);
        _emptyTitleFont = new Font("Segoe UI Semibold", 9.75f, FontStyle.Regular, GraphicsUnit.Point);
        _colorHexFont = new Font("Consolas", 10.0f, FontStyle.Bold, GraphicsUnit.Point);
    }

    private void DisposeFonts()
    {
        _searchFont?.Dispose();
        _sectionFont?.Dispose();
        _rowFont?.Dispose();
        _rowMatchFont?.Dispose();
        _ageFont?.Dispose();
        _metaFont?.Dispose();
        _tagFont?.Dispose();
        _footerFont?.Dispose();
        _buttonFont?.Dispose();
        _previewSansFont?.Dispose();
        _previewMonoFont?.Dispose();
        _emptyTitleFont?.Dispose();
        _colorHexFont?.Dispose();
    }

    private int Scale(int logicalPx)
    {
        float dpi = DeviceDpi > 0 ? DeviceDpi : 96f;
        return (int)Math.Round(logicalPx * (dpi / 96f));
    }

    private float ScaleF(float logicalPx)
    {
        float dpi = DeviceDpi > 0 ? DeviceDpi : 96f;
        return logicalPx * (dpi / 96f);
    }

    private static Rectangle InsetRect(Rectangle r, int inset)
    {
        return new Rectangle(
            r.X + inset,
            r.Y + inset,
            Math.Max(2, r.Width - inset * 2),
            Math.Max(2, r.Height - inset * 2));
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _store.Changed -= Store_Changed;
            _statusTimer.Stop();
            _statusTimer.Dispose();
            _toolTip.Dispose();
            ReleasePreviewImage();
            ClearThumbCache();
            DisposeFonts();
        }
        base.Dispose(disposing);
    }
}
