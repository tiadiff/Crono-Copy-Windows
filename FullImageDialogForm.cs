using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace CronoCopy;

public sealed class FullImageDialogForm : Form
{
    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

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
    private readonly string _imagePath;
    private readonly int _rank;
    private readonly ThemePalette _palette;
    private readonly Func<bool> _onTogglePin;

    private readonly CanvasSurface _canvas;
    private Bitmap? _bitmap;

    private bool _hasNativeDwmBorder;
    private bool _isPinned;
    private bool _actualSize;
    private Point _panOffset;
    private bool _isPanning;
    private Point _panDragStart;
    private Point _panStartOffset;

    private DialogButton _hoveredBtn = DialogButton.None;

    private Rectangle _headerRect;
    private Rectangle _bodyRect;
    private Rectangle _btnZoomRect;
    private Rectangle _btnSaveRect;
    private Rectangle _btnPinRect;
    private Rectangle _btnCopyRect;
    private Rectangle _btnCloseRect;

    private Font _tagFont = null!;
    private Font _metaFont = null!;
    private Font _btnFont = null!;

    public bool CopyRequested { get; private set; }

    private enum DialogButton
    {
        None,
        Zoom,
        Save,
        Pin,
        Copy,
        Close
    }

    private sealed class CanvasSurface : Control
    {
        public CanvasSurface()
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

    public FullImageDialogForm(
        HistoryItem item,
        string imagePath,
        int rank,
        ThemePalette palette,
        Screen targetScreen,
        Func<bool> onTogglePin)
    {
        _item = item;
        _imagePath = imagePath;
        _rank = rank;
        _palette = palette;
        _onTogglePin = onTogglePin;
        _isPinned = item.IsPinned;

        _bitmap = LoadDetachedBitmap(imagePath);

        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        KeyPreview = true;
        AutoScaleMode = AutoScaleMode.Dpi;
        BackColor = _palette.ListBack;
        Text = $"Image #{rank}";

        RebuildFonts();

        Rectangle work = targetScreen.WorkingArea;
        int w = Math.Min(Scale(960), Math.Max(Scale(560), work.Width - Scale(72)));
        int h = Math.Min(Scale(660), Math.Max(Scale(400), work.Height - Scale(72)));
        Bounds = new Rectangle(
            work.Left + (work.Width - w) / 2,
            work.Top + (work.Height - h) / 2,
            w,
            h);

        _canvas = new CanvasSurface { Dock = DockStyle.Fill };
        _canvas.Paint += Canvas_Paint;
        _canvas.MouseMove += Canvas_MouseMove;
        _canvas.MouseLeave += (_, _) =>
        {
            if (_hoveredBtn != DialogButton.None)
            {
                _hoveredBtn = DialogButton.None;
                _canvas.Cursor = Cursors.Default;
                _canvas.Invalidate(_headerRect);
            }
        };
        _canvas.MouseDown += Canvas_MouseDown;
        _canvas.MouseUp += (_, _) =>
        {
            if (_isPanning)
            {
                _isPanning = false;
                _canvas.Capture = false;
                _canvas.Cursor = _actualSize ? Cursors.SizeAll : Cursors.Default;
            }
        };

        Controls.Add(_canvas);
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
            _canvas.Invalidate(_headerRect);
            return true;
        }

        if (keyData == (Keys.Control | Keys.S))
        {
            SaveImageAs();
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
        int btnH = Scale(28);
        int btnY = (headerH - btnH) / 2;
        int gap = Scale(5);

        _headerRect = new Rectangle(0, 0, w, headerH);
        _bodyRect = new Rectangle(0, headerH, w, Math.Max(Scale(80), h - headerH));

        _btnCloseRect = new Rectangle(w - padR - Scale(30), btnY, Scale(30), btnH);
        _btnCopyRect = new Rectangle(_btnCloseRect.Left - gap - Scale(80), btnY, Scale(80), btnH);
        _btnPinRect = new Rectangle(_btnCopyRect.Left - gap - Scale(72), btnY, Scale(72), btnH);
        _btnSaveRect = new Rectangle(_btnPinRect.Left - gap - Scale(68), btnY, Scale(68), btnH);
        _btnZoomRect = new Rectangle(_btnSaveRect.Left - gap - Scale(56), btnY, Scale(56), btnH);
    }

    private void Canvas_Paint(object? sender, PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

        g.Clear(_palette.ListBack);

        // Header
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
        string tagText = "IMAGE";
        int tagW = TextRenderer.MeasureText(g, tagText, _tagFont, new Size(int.MaxValue, tagH), TextFormatFlags.NoPadding).Width + Scale(14);
        var badgeRect = new Rectangle(padL, (_headerRect.Height - tagH) / 2, tagW, tagH);

        UiIcons.FillRoundedRect(g, badgeRect, Scale(5), _palette.TagBack);
        TextRenderer.DrawText(
            g,
            tagText,
            _tagFont,
            badgeRect,
            _palette.TextPrimary,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);

        DateTime localTime = _item.CopiedAtUtc.ToLocalTime();
        string sizeText = FormatFileSize(_item.ImageByteSize);
        string meta = $"{localTime:yyyy-MM-dd HH:mm}  ·  {_item.ImageWidth} × {_item.ImageHeight}  ·  {sizeText}";
        var metaRect = new Rectangle(
            badgeRect.Right + Scale(10),
            0,
            Math.Max(Scale(60), _btnZoomRect.Left - badgeRect.Right - Scale(18)),
            _headerRect.Height);

        TextRenderer.DrawText(
            g,
            meta,
            _metaFont,
            metaRect,
            _palette.TextMuted,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

        float stroke = ScaleF(1.25f);

        // Zoom toggle (Fit / 100%)
        DrawGhostTextButton(g, _btnZoomRect, _actualSize ? "100%" : "Fit", _hoveredBtn == DialogButton.Zoom, _actualSize);

        // Save button
        bool saveHover = _hoveredBtn == DialogButton.Save;
        if (saveHover)
        {
            UiIcons.FillRoundedRect(g, _btnSaveRect, Scale(6), _palette.ControlHoverBack);
        }
        Color saveFg = saveHover ? _palette.TextStrong : _palette.TextSecondary;
        var saveIconRect = new Rectangle(_btnSaveRect.Left + Scale(8), _btnSaveRect.Top + (_btnSaveRect.Height - Scale(14)) / 2, Scale(14), Scale(14));
        UiIcons.DrawSave(g, saveIconRect, saveFg, stroke);
        var saveTextRect = new Rectangle(saveIconRect.Right + Scale(4), _btnSaveRect.Top, _btnSaveRect.Right - saveIconRect.Right - Scale(6), _btnSaveRect.Height);
        TextRenderer.DrawText(g, "Save", _btnFont, saveTextRect, saveFg, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);

        // Pin button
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
        TextRenderer.DrawText(g, _isPinned ? "Pinned" : "Pin", _btnFont, pinTextRect, pinFg, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);

        // Copy primary CTA
        bool copyHover = _hoveredBtn == DialogButton.Copy;
        UiIcons.FillRoundedRect(g, _btnCopyRect, Scale(6), copyHover ? _palette.PrimaryButtonHoverBack : _palette.PrimaryButtonBack);
        var copyIconRect = new Rectangle(_btnCopyRect.Left + Scale(11), _btnCopyRect.Top + (_btnCopyRect.Height - Scale(14)) / 2, Scale(14), Scale(14));
        UiIcons.DrawCopy(g, copyIconRect, _palette.PrimaryButtonText, stroke);
        var copyTextRect = new Rectangle(copyIconRect.Right + Scale(5), _btnCopyRect.Top, _btnCopyRect.Right - copyIconRect.Right - Scale(8), _btnCopyRect.Height);
        TextRenderer.DrawText(g, "Copy", _btnFont, copyTextRect, _palette.PrimaryButtonText, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);

        // Close button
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

        // Image viewport
        DrawImageBody(g);

        if (!_hasNativeDwmBorder)
        {
            using var outerPen = new Pen(_palette.WindowBorder, 1f);
            g.DrawRectangle(outerPen, 0, 0, ClientSize.Width - 1, ClientSize.Height - 1);
        }
    }

    private void DrawImageBody(Graphics g)
    {
        if (_bitmap == null)
        {
            TextRenderer.DrawText(
                g,
                "Image file is no longer available.",
                _metaFont,
                _bodyRect,
                _palette.TextMuted,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
            return;
        }

        GraphicsState state = g.Save();
        g.SetClip(_bodyRect);
        try
        {
            int pad = Scale(24);
            int availW = Math.Max(Scale(40), _bodyRect.Width - pad * 2);
            int availH = Math.Max(Scale(40), _bodyRect.Height - pad * 2);

            int drawW;
            int drawH;
            if (_actualSize)
            {
                drawW = _bitmap.Width;
                drawH = _bitmap.Height;
            }
            else
            {
                float scale = Math.Min(1f, Math.Min(availW / (float)_bitmap.Width, availH / (float)_bitmap.Height));
                drawW = Math.Max(1, (int)Math.Round(_bitmap.Width * scale));
                drawH = Math.Max(1, (int)Math.Round(_bitmap.Height * scale));
            }

            int x = _bodyRect.Left + (_bodyRect.Width - drawW) / 2 + (_actualSize ? _panOffset.X : 0);
            int y = _bodyRect.Top + (_bodyRect.Height - drawH) / 2 + (_actualSize ? _panOffset.Y : 0);
            var imgRect = new Rectangle(x, y, drawW, drawH);

            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.DrawImage(_bitmap, imgRect);

            using var framePen = new Pen(_palette.WindowBorder, 1f);
            g.DrawRectangle(framePen, imgRect);
        }
        finally
        {
            g.Restore(state);
        }
    }

    private void DrawGhostTextButton(Graphics g, Rectangle rect, string text, bool hovered, bool active)
    {
        if (active)
        {
            UiIcons.FillRoundedRect(g, rect, Scale(5), _palette.ControlActiveBack);
        }
        else if (hovered)
        {
            UiIcons.FillRoundedRect(g, rect, Scale(5), _palette.ControlHoverBack);
        }

        Color fg = active ? _palette.TextStrong : (hovered ? _palette.TextPrimary : _palette.TextSecondary);
        TextRenderer.DrawText(
            g,
            text,
            _btnFont,
            rect,
            fg,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
    }

    private void Canvas_MouseMove(object? sender, MouseEventArgs e)
    {
        Point pt = e.Location;

        if (_isPanning && _actualSize)
        {
            _panOffset = new Point(
                _panStartOffset.X + (pt.X - _panDragStart.X),
                _panStartOffset.Y + (pt.Y - _panDragStart.Y));
            _canvas.Invalidate(_bodyRect);
            return;
        }

        DialogButton next = DialogButton.None;
        if (_btnZoomRect.Contains(pt)) next = DialogButton.Zoom;
        else if (_btnSaveRect.Contains(pt)) next = DialogButton.Save;
        else if (_btnPinRect.Contains(pt)) next = DialogButton.Pin;
        else if (_btnCopyRect.Contains(pt)) next = DialogButton.Copy;
        else if (_btnCloseRect.Contains(pt)) next = DialogButton.Close;

        if (next != _hoveredBtn)
        {
            _hoveredBtn = next;
            _canvas.Cursor = next != DialogButton.None
                ? Cursors.Hand
                : (_actualSize && _bodyRect.Contains(pt) ? Cursors.SizeAll : Cursors.Default);
            _canvas.Invalidate(_headerRect);
        }
    }

    private void Canvas_MouseDown(object? sender, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left)
            return;

        Point pt = e.Location;

        if (_btnZoomRect.Contains(pt))
        {
            _actualSize = !_actualSize;
            _panOffset = Point.Empty;
            _canvas.Invalidate();
            return;
        }

        if (_btnSaveRect.Contains(pt))
        {
            SaveImageAs();
            return;
        }

        if (_btnPinRect.Contains(pt))
        {
            _isPinned = _onTogglePin();
            _canvas.Invalidate(_headerRect);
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
            return;
        }

        if (_actualSize && _bodyRect.Contains(pt))
        {
            _isPanning = true;
            _panDragStart = pt;
            _panStartOffset = _panOffset;
            _canvas.Capture = true;
        }
    }

    private void SaveImageAs()
    {
        if (!File.Exists(_imagePath))
            return;

        using var sfd = new SaveFileDialog
        {
            Title = "Save Image",
            Filter = "PNG Image (*.png)|*.png",
            DefaultExt = "png",
            FileName = $"CronoCopy_{_item.CopiedAtUtc.ToLocalTime():yyyyMMdd_HHmmss}.png"
        };

        if (sfd.ShowDialog(this) == DialogResult.OK)
        {
            try
            {
                File.Copy(_imagePath, sfd.FileName, overwrite: true);
            }
            catch
            {
                // Ignore transient write error
            }
        }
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

    private static string FormatFileSize(long bytes)
    {
        if (bytes < 1024)
            return $"{bytes} B";
        if (bytes < 1024 * 1024)
            return $"{bytes / 1024.0:0.#} KB";
        return $"{bytes / (1024.0 * 1024.0):0.##} MB";
    }

    private void RebuildFonts()
    {
        DisposeFonts();
        _tagFont = new Font("Segoe UI Semibold", 8.0f, FontStyle.Regular, GraphicsUnit.Point);
        _metaFont = new Font("Segoe UI", 8.5f, FontStyle.Regular, GraphicsUnit.Point);
        _btnFont = new Font("Segoe UI Semibold", 8.25f, FontStyle.Regular, GraphicsUnit.Point);
    }

    private void DisposeFonts()
    {
        _tagFont?.Dispose();
        _metaFont?.Dispose();
        _btnFont?.Dispose();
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
            _bitmap?.Dispose();
            _bitmap = null;
            DisposeFonts();
        }
        base.Dispose(disposing);
    }
}
