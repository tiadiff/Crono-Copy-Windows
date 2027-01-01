using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace CronoCopy;

public sealed class FullTextDialogForm : Form
{
    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
    private static extern int SetWindowTheme(IntPtr hwnd, string? pszSubAppName, string? pszSubIdList);

    [DllImport("user32.dll")]
    private static extern bool ReleaseCapture();

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr hWnd, int msg, int wParam, int lParam);

    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    private const int DWMWA_BORDER_COLOR = 34;
    private const int DWMWCP_ROUND = 2;
    private const int WM_NCLBUTTONDOWN = 0x00A1;
    private const int HTCAPTION = 0x0002;

    private readonly HistoryItem _item;
    private readonly int _rank;
    private readonly ThemePalette _palette;
    private readonly Func<bool> _onTogglePin;
    private readonly string _normalizedRawText;
    private readonly string? _prettyJsonText;
    private readonly int _lineCount;

    private readonly HeaderSurface _chrome;
    private readonly RichTextBox _textView;

    private bool _hasNativeDwmBorder;
    private bool _isPinned;
    private bool _wordWrap = true;
    private bool _useMonospace;
    private bool _prettyFormatted;

    private DialogButton _hoveredBtn = DialogButton.None;

    private Rectangle _headerRect;
    private Rectangle _bodyAreaRect;
    private Rectangle _btnPrettyRect;
    private Rectangle _btnMonoRect;
    private Rectangle _btnWrapRect;
    private Rectangle _btnPinRect;
    private Rectangle _btnCopyRect;
    private Rectangle _btnCloseRect;

    private Font _tagFont = null!;
    private Font _metaFont = null!;
    private Font _btnFont = null!;
    private Font _sansBodyFont = null!;
    private Font _monoBodyFont = null!;

    public bool CopyRequested { get; private set; }

    private enum DialogButton
    {
        None,
        PrettyJson,
        Mono,
        Wrap,
        Pin,
        Copy,
        Close
    }

    private sealed class HeaderSurface : Control
    {
        public HeaderSurface()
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

    public FullTextDialogForm(
        HistoryItem item,
        int rank,
        ThemePalette palette,
        Screen targetScreen,
        Func<bool> onTogglePin)
    {
        _item = item;
        _rank = rank;
        _palette = palette;
        _onTogglePin = onTogglePin;
        _isPinned = item.IsPinned;

        _normalizedRawText = Regex.Replace(item.Text, @"\r\n|\n|\r", Environment.NewLine);
        _lineCount = _normalizedRawText.Split(Environment.NewLine).Length;
        _prettyJsonText = TryFormatJson(item.Text);
        _useMonospace = LooksLikeStructuredOrCode(item.Text);

        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        KeyPreview = true;
        AutoScaleMode = AutoScaleMode.Dpi;
        BackColor = _palette.PreviewBack;
        Text = $"Item #{rank}";

        RebuildFonts();

        Rectangle work = targetScreen.WorkingArea;
        int w = Math.Min(Scale(860), Math.Max(Scale(520), work.Width - Scale(80)));
        int h = Math.Min(Scale(580), Math.Max(Scale(360), work.Height - Scale(80)));
        Bounds = new Rectangle(
            work.Left + (work.Width - w) / 2,
            work.Top + (work.Height - h) / 2,
            w,
            h);

        _chrome = new HeaderSurface { Dock = DockStyle.Fill };
        _chrome.Paint += Chrome_Paint;
        _chrome.MouseMove += Chrome_MouseMove;
        _chrome.MouseLeave += (_, _) =>
        {
            if (_hoveredBtn != DialogButton.None)
            {
                _hoveredBtn = DialogButton.None;
                _chrome.Cursor = Cursors.Default;
                _chrome.Invalidate(_headerRect);
            }
        };
        _chrome.MouseDown += Chrome_MouseDown;

        _textView = new RichTextBox
        {
            BorderStyle = BorderStyle.None,
            ReadOnly = true,
            Multiline = true,
            WordWrap = _wordWrap,
            DetectUrls = false,
            ShortcutsEnabled = true,
            ScrollBars = RichTextBoxScrollBars.Vertical,
            BackColor = _palette.PreviewBack,
            ForeColor = _palette.TextPrimary,
            Font = _useMonospace ? _monoBodyFont : _sansBodyFont,
            Text = _normalizedRawText
        };
        _textView.HandleCreated += (_, _) => ApplyScrollbarTheme();
        _textView.SelectionStart = 0;
        _textView.SelectionLength = 0;

        _chrome.Controls.Add(_textView);
        Controls.Add(_chrome);

        RecalculateLayout();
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

        ApplyScrollbarTheme();
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        RecalculateLayout();
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Escape)
        {
            Close();
            return true;
        }

        if (keyData == (Keys.Control | Keys.P))
        {
            _isPinned = _onTogglePin();
            _chrome.Invalidate(_headerRect);
            return true;
        }

        if (keyData == (Keys.Control | Keys.Enter))
        {
            CopyRequested = true;
            Close();
            return true;
        }

        return base.ProcessCmdKey(ref msg, keyData);
    }

    private void RecalculateLayout()
    {
        int w = ClientSize.Width;
        int h = ClientSize.Height;
        if (w <= 0 || h <= 0)
            return;

        int headerH = Scale(48);
        int padR = Scale(12);

        _headerRect = new Rectangle(0, 0, w, headerH);
        _bodyAreaRect = new Rectangle(0, headerH, w, Math.Max(Scale(60), h - headerH));

        int btnH = Scale(28);
        int btnY = (headerH - btnH) / 2;
        int gap = Scale(5);

        _btnCloseRect = new Rectangle(w - padR - Scale(30), btnY, Scale(30), btnH);
        _btnCopyRect = new Rectangle(_btnCloseRect.Left - gap - Scale(80), btnY, Scale(80), btnH);
        _btnPinRect = new Rectangle(_btnCopyRect.Left - gap - Scale(72), btnY, Scale(72), btnH);
        _btnWrapRect = new Rectangle(_btnPinRect.Left - gap - Scale(52), btnY, Scale(52), btnH);
        _btnMonoRect = new Rectangle(_btnWrapRect.Left - gap - Scale(52), btnY, Scale(52), btnH);
        _btnPrettyRect = _prettyJsonText != null
            ? new Rectangle(_btnMonoRect.Left - gap - Scale(52), btnY, Scale(52), btnH)
            : Rectangle.Empty;

        if (_textView != null)
        {
            int padX = Scale(20);
            int padY = Scale(16);
            _textView.Bounds = new Rectangle(
                _bodyAreaRect.Left + padX,
                _bodyAreaRect.Top + padY,
                Math.Max(Scale(60), _bodyAreaRect.Width - padX * 2),
                Math.Max(Scale(60), _bodyAreaRect.Height - padY * 2));
        }
    }

    private void Chrome_Paint(object? sender, PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

        g.Clear(_palette.PreviewBack);

        using (var headerBrush = new SolidBrush(_palette.HeaderBack))
        {
            g.FillRectangle(headerBrush, _headerRect);
        }

        using (var divPen = new Pen(_palette.Divider, 1f))
        {
            g.DrawLine(divPen, 0, _headerRect.Bottom - 1, _headerRect.Width, _headerRect.Bottom - 1);
        }

        int padL = Scale(16);
        int tagH = Scale(22);
        string rankText = $"#{_rank}";
        int tagW = Math.Max(Scale(34), TextRenderer.MeasureText(g, rankText, _tagFont, new Size(int.MaxValue, tagH), TextFormatFlags.NoPadding).Width + Scale(14));
        var badgeRect = new Rectangle(padL, (_headerRect.Height - tagH) / 2, tagW, tagH);

        UiIcons.FillRoundedRect(g, badgeRect, Scale(5), _palette.TagBack);
        TextRenderer.DrawText(
            g,
            rankText,
            _tagFont,
            badgeRect,
            _palette.TextPrimary,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);

        int leftEdgeOfButtons = (_prettyJsonText != null ? _btnPrettyRect.Left : _btnMonoRect.Left) - Scale(10);
        DateTime localTime = _item.CopiedAtUtc.ToLocalTime();
        string meta = $"{localTime:yyyy-MM-dd HH:mm}  ·  {_item.Text.Length:N0} chars  ·  {_lineCount:N0} {(_lineCount == 1 ? "line" : "lines")}";
        var metaRect = new Rectangle(
            badgeRect.Right + Scale(10),
            0,
            Math.Max(Scale(60), leftEdgeOfButtons - badgeRect.Right - Scale(10)),
            _headerRect.Height);

        TextRenderer.DrawText(
            g,
            meta,
            _metaFont,
            metaRect,
            _palette.TextMuted,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

        // Borderless ghost toggles
        if (_prettyJsonText != null)
        {
            DrawGhostButton(g, _btnPrettyRect, "JSON", _hoveredBtn == DialogButton.PrettyJson, _prettyFormatted);
        }

        DrawGhostButton(g, _btnMonoRect, "Mono", _hoveredBtn == DialogButton.Mono, _useMonospace);
        DrawGhostButton(g, _btnWrapRect, "Wrap", _hoveredBtn == DialogButton.Wrap, _wordWrap);

        // Pin ghost button
        float stroke = ScaleF(1.25f);
        bool pinHover = _hoveredBtn == DialogButton.Pin;
        if (_isPinned)
        {
            UiIcons.FillRoundedRect(g, _btnPinRect, Scale(6), pinHover ? _palette.ControlActiveBack : _palette.TagBack);
        }
        else if (pinHover)
        {
            UiIcons.FillRoundedRect(g, _btnPinRect, Scale(6), _palette.ControlHoverBack);
        }

        Color pinFg = (_isPinned || pinHover) ? _palette.TextStrong : _palette.TextSecondary;
        var pinIconRect = new Rectangle(_btnPinRect.Left + Scale(8), _btnPinRect.Top + (_btnPinRect.Height - Scale(14)) / 2, Scale(14), Scale(14));
        UiIcons.DrawPushpin(g, pinIconRect, pinFg, filled: _isPinned, stroke);
        var pinTextRect = new Rectangle(pinIconRect.Right + Scale(4), _btnPinRect.Top, _btnPinRect.Right - pinIconRect.Right - Scale(6), _btnPinRect.Height);
        TextRenderer.DrawText(
            g,
            _isPinned ? "Pinned" : "Pin",
            _btnFont,
            pinTextRect,
            pinFg,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);

        // Primary monochrome Copy CTA
        bool copyHover = _hoveredBtn == DialogButton.Copy;
        UiIcons.FillRoundedRect(
            g,
            _btnCopyRect,
            Scale(6),
            copyHover ? _palette.PrimaryButtonHoverBack : _palette.PrimaryButtonBack);

        var copyIconRect = new Rectangle(_btnCopyRect.Left + Scale(11), _btnCopyRect.Top + (_btnCopyRect.Height - Scale(14)) / 2, Scale(14), Scale(14));
        UiIcons.DrawCopy(g, copyIconRect, _palette.PrimaryButtonText, stroke);
        var copyTextRect = new Rectangle(copyIconRect.Right + Scale(5), _btnCopyRect.Top, _btnCopyRect.Right - copyIconRect.Right - Scale(8), _btnCopyRect.Height);
        TextRenderer.DrawText(
            g,
            "Copy",
            _btnFont,
            copyTextRect,
            _palette.PrimaryButtonText,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);

        // Vector Close icon
        bool closeHover = _hoveredBtn == DialogButton.Close;
        if (closeHover)
        {
            UiIcons.FillRoundedRect(g, _btnCloseRect, Scale(6), _palette.ControlHoverBack);
        }
        UiIcons.DrawClose(
            g,
            new Rectangle(_btnCloseRect.X + Scale(6), _btnCloseRect.Y + Scale(6), Math.Max(4, _btnCloseRect.Width - Scale(12)), Math.Max(4, _btnCloseRect.Height - Scale(12))),
            closeHover ? _palette.TextStrong : _palette.TextSecondary,
            ScaleF(1.35f));

        if (!_hasNativeDwmBorder)
        {
            using var outerPen = new Pen(_palette.WindowBorder, 1f);
            g.DrawRectangle(outerPen, 0, 0, ClientSize.Width - 1, ClientSize.Height - 1);
        }
    }

    private void DrawGhostButton(Graphics g, Rectangle rect, string text, bool hovered, bool active)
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
                : _palette.TextSecondary;

        TextRenderer.DrawText(
            g,
            text,
            _btnFont,
            rect,
            fg,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
    }

    private void Chrome_MouseMove(object? sender, MouseEventArgs e)
    {
        Point pt = e.Location;
        DialogButton next = DialogButton.None;

        if (!_btnPrettyRect.IsEmpty && _btnPrettyRect.Contains(pt))
            next = DialogButton.PrettyJson;
        else if (_btnMonoRect.Contains(pt))
            next = DialogButton.Mono;
        else if (_btnWrapRect.Contains(pt))
            next = DialogButton.Wrap;
        else if (_btnPinRect.Contains(pt))
            next = DialogButton.Pin;
        else if (_btnCopyRect.Contains(pt))
            next = DialogButton.Copy;
        else if (_btnCloseRect.Contains(pt))
            next = DialogButton.Close;

        if (next != _hoveredBtn)
        {
            _hoveredBtn = next;
            _chrome.Cursor = next != DialogButton.None ? Cursors.Hand : Cursors.Default;
            _chrome.Invalidate(_headerRect);
        }
    }

    private void Chrome_MouseDown(object? sender, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left)
            return;

        Point pt = e.Location;

        if (!_btnPrettyRect.IsEmpty && _btnPrettyRect.Contains(pt) && _prettyJsonText != null)
        {
            _prettyFormatted = !_prettyFormatted;
            _textView.Text = _prettyFormatted ? _prettyJsonText : _normalizedRawText;
            _textView.SelectionStart = 0;
            _textView.SelectionLength = 0;
            _chrome.Invalidate(_headerRect);
            return;
        }

        if (_btnMonoRect.Contains(pt))
        {
            _useMonospace = !_useMonospace;
            _textView.Font = _useMonospace ? _monoBodyFont : _sansBodyFont;
            _chrome.Invalidate(_headerRect);
            return;
        }

        if (_btnWrapRect.Contains(pt))
        {
            _wordWrap = !_wordWrap;
            _textView.WordWrap = _wordWrap;
            _textView.ScrollBars = _wordWrap ? RichTextBoxScrollBars.Vertical : RichTextBoxScrollBars.Both;
            _chrome.Invalidate(_headerRect);
            return;
        }

        if (_btnPinRect.Contains(pt))
        {
            _isPinned = _onTogglePin();
            _chrome.Invalidate(_headerRect);
            return;
        }

        if (_btnCopyRect.Contains(pt))
        {
            CopyRequested = true;
            Close();
            return;
        }

        if (_btnCloseRect.Contains(pt))
        {
            Close();
            return;
        }

        if (_headerRect.Contains(pt))
        {
            ReleaseCapture();
            _ = SendMessage(Handle, WM_NCLBUTTONDOWN, HTCAPTION, 0);
        }
    }

    private void ApplyScrollbarTheme()
    {
        if (_textView == null || !_textView.IsHandleCreated)
            return;

        try
        {
            _ = SetWindowTheme(_textView.Handle, _palette.IsDark ? "DarkMode_Explorer" : "Explorer", null);
        }
        catch
        {
            // Ignore on unsupported Windows versions
        }
    }

    private static bool LooksLikeStructuredOrCode(string text)
    {
        string trimmed = text.TrimStart();
        if (trimmed.StartsWith('{') || trimmed.StartsWith('[') || trimmed.StartsWith('<'))
            return true;

        return text.Contains('\t') ||
               text.Contains("();") ||
               text.Contains(" => ") ||
               text.Contains("SELECT ", StringComparison.OrdinalIgnoreCase);
    }

    private static string? TryFormatJson(string raw)
    {
        if (raw.Length > 300_000)
            return null;

        string trimmed = raw.Trim();
        if (trimmed.Length < 2)
            return null;

        bool maybeObj = trimmed.StartsWith('{') && trimmed.EndsWith('}');
        bool maybeArr = trimmed.StartsWith('[') && trimmed.EndsWith(']');
        if (!maybeObj && !maybeArr)
            return null;

        try
        {
            using JsonDocument doc = JsonDocument.Parse(trimmed);
            string formatted = JsonSerializer.Serialize(doc.RootElement, new JsonSerializerOptions
            {
                WriteIndented = true
            });
            return Regex.Replace(formatted, @"\r\n|\n|\r", Environment.NewLine);
        }
        catch
        {
            return null;
        }
    }

    private void RebuildFonts()
    {
        DisposeFonts();
        _tagFont = new Font("Segoe UI Semibold", 8.25f, FontStyle.Regular, GraphicsUnit.Point);
        _metaFont = new Font("Segoe UI", 8.5f, FontStyle.Regular, GraphicsUnit.Point);
        _btnFont = new Font("Segoe UI Semibold", 8.25f, FontStyle.Regular, GraphicsUnit.Point);
        _sansBodyFont = new Font("Segoe UI", 10.0f, FontStyle.Regular, GraphicsUnit.Point);
        _monoBodyFont = new Font("Consolas", 9.75f, FontStyle.Regular, GraphicsUnit.Point);
    }

    private void DisposeFonts()
    {
        _tagFont?.Dispose();
        _metaFont?.Dispose();
        _btnFont?.Dispose();
        _sansBodyFont?.Dispose();
        _monoBodyFont?.Dispose();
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

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            DisposeFonts();
        }
        base.Dispose(disposing);
    }
}
