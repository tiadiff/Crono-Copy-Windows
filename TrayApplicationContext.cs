using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace CronoCopy;

public sealed class TrayApplicationContext : ApplicationContext
{
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    private readonly HistoryStore _historyStore;
    private readonly ClipboardMonitor _clipboardMonitor;
    private readonly HistoryFlyoutForm _flyout;
    private readonly NotifyIcon _trayIcon;
    private readonly ContextMenuStrip _contextMenu;

    private readonly ToolStripMenuItem _openMenuItem;
    private readonly ToolStripMenuItem _startupMenuItem;
    private readonly ToolStripMenuItem _themeSystemItem;
    private readonly ToolStripMenuItem _themeDarkItem;
    private readonly ToolStripMenuItem _themeLightItem;
    private readonly ToolStripMenuItem _clearMenuItem;
    private readonly ToolStripMenuItem _exitMenuItem;

    private readonly RegisteredWaitHandle? _externalShowWaitHandle;
    private readonly SynchronizationContext _uiSyncContext;

    private string? _ignoreNextClipboardText;
    private string? _ignoreNextImageHash;

    public TrayApplicationContext(EventWaitHandle? showFlyoutSignal = null)
    {
        _uiSyncContext = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();

        StartupManager.RefreshPathIfEnabled();

        _historyStore = new HistoryStore();
        _flyout = new HistoryFlyoutForm(_historyStore, CopyFromHistory);

        // Utility menu shown ONLY on Ctrl + Click (Left or Right) on the tray icon
        _contextMenu = new ContextMenuStrip();

        _openMenuItem = new ToolStripMenuItem(
            "Open History (Ctrl+Shift+V)",
            null,
            (_, _) => _flyout.ShowFlyout())
        {
            Font = new Font(_contextMenu.Font, FontStyle.Bold)
        };

        _startupMenuItem = new ToolStripMenuItem("Start with Windows", null, StartupMenuItem_Click);

        var themeMenu = new ToolStripMenuItem("Theme");
        _themeSystemItem = new ToolStripMenuItem("System Default", null, (_, _) => SetTheme(AppThemeMode.System));
        _themeDarkItem = new ToolStripMenuItem("Dark", null, (_, _) => SetTheme(AppThemeMode.Dark));
        _themeLightItem = new ToolStripMenuItem("Light", null, (_, _) => SetTheme(AppThemeMode.Light));
        themeMenu.DropDownItems.AddRange(new ToolStripItem[]
        {
            _themeSystemItem,
            _themeDarkItem,
            _themeLightItem
        });

        _clearMenuItem = new ToolStripMenuItem("Clear History...", null, ClearHistory_Click);
        _exitMenuItem = new ToolStripMenuItem("Exit", null, Exit_Click);

        _contextMenu.Items.Add(_openMenuItem);
        _contextMenu.Items.Add(new ToolStripSeparator());
        _contextMenu.Items.Add(_startupMenuItem);
        _contextMenu.Items.Add(themeMenu);
        _contextMenu.Items.Add(_clearMenuItem);
        _contextMenu.Items.Add(new ToolStripSeparator());
        _contextMenu.Items.Add(_exitMenuItem);

        // Do NOT bind ContextMenuStrip directly so both Left-click and Right-click open the unified flyout
        _trayIcon = new NotifyIcon
        {
            Icon = LoadTrayIcon(),
            Visible = true,
            Text = "Crono-Copy (Click: History | Ctrl+Click: Menu)"
        };
        _trayIcon.MouseUp += TrayIcon_MouseUp;

        _clipboardMonitor = new ClipboardMonitor();
        _clipboardMonitor.ClipboardChanged += ClipboardMonitor_ClipboardChanged;
        _clipboardMonitor.ClipboardImageChanged += ClipboardMonitor_ClipboardImageChanged;
        _clipboardMonitor.HotkeyPressed += (_, _) => ToggleOrShowFlyout();

        SystemEvents.SessionEnding += SystemEvents_SessionEnding;
        Application.ApplicationExit += Application_ApplicationExit;

        if (showFlyoutSignal != null)
        {
            _externalShowWaitHandle = ThreadPool.RegisterWaitForSingleObject(
                showFlyoutSignal,
                (_, _) => _uiSyncContext.Post(_ => _flyout.ShowFlyout(), null),
                null,
                Timeout.Infinite,
                executeOnlyOnce: false);
        }
    }

    private static Icon LoadTrayIcon()
    {
        try
        {
            string iconPath = Path.Combine(AppContext.BaseDirectory, "icon.ico");
            if (File.Exists(iconPath))
            {
                return new Icon(iconPath);
            }

            string? exePath = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(exePath))
            {
                Icon? assoc = Icon.ExtractAssociatedIcon(exePath);
                if (assoc != null)
                    return assoc;
            }
        }
        catch
        {
            // Fallback below
        }

        return SystemIcons.Application;
    }

    private void TrayIcon_MouseUp(object? sender, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left && e.Button != MouseButtons.Right)
            return;

        bool ctrlHeld = (Control.ModifierKeys & Keys.Control) == Keys.Control;

        // Ctrl + Click (Left or Right) opens the monochrome utility settings menu
        if (ctrlHeld)
        {
            if (_flyout.Visible)
            {
                _flyout.Hide();
            }

            ShowUtilityMenuAtCursor();
            return;
        }

        // Unified consistent 200-item split-view flyout on both Left-Click and Right-Click
        ToggleOrShowFlyout();
    }

    private void ShowUtilityMenuAtCursor()
    {
        RefreshUtilityMenuState();
        if (_clipboardMonitor.IsHandleCreated)
        {
            SetForegroundWindow(_clipboardMonitor.Handle);
        }
        _contextMenu.Show(Cursor.Position);
    }

    private void ToggleOrShowFlyout()
    {
        if (_flyout.Visible)
        {
            _flyout.Hide();
            return;
        }

        if (Environment.TickCount64 - _flyout.LastAutoHideTick < 260)
        {
            return;
        }

        _flyout.ShowFlyout();
    }

    private void RefreshUtilityMenuState()
    {
        ThemePalette palette = ThemePalette.Resolve(_historyStore.Settings.Theme);
        _contextMenu.Renderer = new MonochromeMenuRenderer(palette);
        _contextMenu.BackColor = palette.HeaderBack;
        _contextMenu.ForeColor = palette.TextPrimary;

        foreach (ToolStripItem item in _contextMenu.Items)
        {
            item.ForeColor = palette.TextPrimary;
            if (item is ToolStripMenuItem mi && mi.HasDropDownItems)
            {
                mi.DropDown.BackColor = palette.HeaderBack;
                foreach (ToolStripItem sub in mi.DropDownItems)
                {
                    sub.ForeColor = palette.TextPrimary;
                }
            }
        }

        _startupMenuItem.Checked = StartupManager.IsEnabled();

        AppThemeMode currentTheme = _historyStore.Settings.Theme;
        _themeSystemItem.Checked = currentTheme == AppThemeMode.System;
        _themeDarkItem.Checked = currentTheme == AppThemeMode.Dark;
        _themeLightItem.Checked = currentTheme == AppThemeMode.Light;

        int unpinned = _historyStore.UnpinnedCount;
        int pinned = _historyStore.PinnedCount;
        int total = unpinned + pinned;
        _clearMenuItem.Enabled = total > 0;
        _clearMenuItem.Text = unpinned > 0
            ? $"Clear Unpinned History ({unpinned})..."
            : (pinned > 0 ? $"Clear Pinned History ({pinned})..." : "Clear History");
    }

    private void StartupMenuItem_Click(object? sender, EventArgs e)
    {
        bool target = !StartupManager.IsEnabled();
        StartupManager.SetEnabled(target);
    }

    private void SetTheme(AppThemeMode mode)
    {
        _historyStore.SetTheme(mode);
        _flyout.RefreshTheme();
    }

    private void ClipboardMonitor_ClipboardChanged(object? sender, string text)
    {
        if (string.Equals(text, _ignoreNextClipboardText, StringComparison.Ordinal))
        {
            _ignoreNextClipboardText = null;
            return;
        }

        _ignoreNextImageHash = null;
        _historyStore.AddOrPromote(text);
    }

    private void ClipboardMonitor_ClipboardImageChanged(object? sender, ClipboardImagePayload payload)
    {
        string hash = HistoryStore.ComputeImageHash(payload.PngBytes);
        if (string.Equals(hash, _ignoreNextImageHash, StringComparison.OrdinalIgnoreCase))
        {
            _ignoreNextImageHash = null;
            return;
        }

        _ignoreNextClipboardText = null;
        _historyStore.AddOrPromoteImage(payload.PngBytes, payload.Width, payload.Height);
    }

    private void CopyFromHistory(HistoryItem item)
    {
        if (item.IsImage)
        {
            CopyImageFromHistory(item);
            return;
        }

        string textToCopy = item.Text;
        _ignoreNextClipboardText = textToCopy;
        _ignoreNextImageHash = null;

        for (int attempt = 0; attempt < 3; attempt++)
        {
            try
            {
                Clipboard.SetText(textToCopy);
                break;
            }
            catch
            {
                Thread.Sleep(40);
            }
        }

        _historyStore.AddOrPromote(textToCopy);
    }

    private void CopyImageFromHistory(HistoryItem item)
    {
        string? imagePath = _historyStore.GetImagePath(item);
        if (string.IsNullOrEmpty(imagePath) || !File.Exists(imagePath))
            return;

        byte[] pngBytes;
        try
        {
            pngBytes = File.ReadAllBytes(imagePath);
        }
        catch
        {
            return;
        }

        if (pngBytes.Length == 0)
            return;

        _ignoreNextImageHash = !string.IsNullOrWhiteSpace(item.ImageHash)
            ? item.ImageHash
            : HistoryStore.ComputeImageHash(pngBytes);
        _ignoreNextClipboardText = null;

        for (int attempt = 0; attempt < 3; attempt++)
        {
            try
            {
                using var decodeStream = new MemoryStream(pngBytes);
                using var tempImg = Image.FromStream(decodeStream);
                using var bitmap = new Bitmap(tempImg);
                using var pngFormatStream = new MemoryStream(pngBytes);

                var dataObj = new DataObject();
                dataObj.SetImage(bitmap);
                dataObj.SetData("PNG", pngFormatStream);

                Clipboard.SetDataObject(dataObj, copy: true);
                break;
            }
            catch
            {
                Thread.Sleep(50);
            }
        }

        _historyStore.PromoteExistingImage(item);
    }

    private void ClearHistory_Click(object? sender, EventArgs e)
    {
        int unpinned = _historyStore.UnpinnedCount;
        int pinned = _historyStore.PinnedCount;
        if (unpinned == 0 && pinned == 0)
            return;

        if (unpinned > 0)
        {
            string msg = pinned > 0
                ? $"Clear all {unpinned} unpinned items?\n\nYour {pinned} pinned {(pinned == 1 ? "item" : "items")} will remain pinned at the top."
                : $"Clear all {unpinned} saved clipboard items?";

            DialogResult result = MessageBox.Show(
                msg,
                "Crono-Copy",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning,
                MessageBoxDefaultButton.Button2);

            if (result == DialogResult.Yes)
            {
                _historyStore.Clear(includePinned: false);
            }
        }
        else
        {
            DialogResult result = MessageBox.Show(
                $"Only {pinned} pinned {(pinned == 1 ? "item" : "items")} remain.\nDo you want to unpin and delete all of them?",
                "Crono-Copy",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning,
                MessageBoxDefaultButton.Button2);

            if (result == DialogResult.Yes)
            {
                _historyStore.Clear(includePinned: true);
            }
        }
    }

    private void SystemEvents_SessionEnding(object sender, SessionEndingEventArgs e)
    {
        _historyStore.Flush();
    }

    private void Application_ApplicationExit(object? sender, EventArgs e)
    {
        _historyStore.Flush();
    }

    private void Exit_Click(object? sender, EventArgs e)
    {
        _historyStore.Flush();
        _trayIcon.Visible = false;
        _flyout.Close();
        _clipboardMonitor.Dispose();
        Application.Exit();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            SystemEvents.SessionEnding -= SystemEvents_SessionEnding;
            Application.ApplicationExit -= Application_ApplicationExit;
            _externalShowWaitHandle?.Unregister(null);
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
            _contextMenu.Dispose();
            _flyout.Dispose();
            _clipboardMonitor.Dispose();
        }

        base.Dispose(disposing);
    }

    private sealed class MonochromeMenuRenderer : ToolStripProfessionalRenderer
    {
        private readonly ThemePalette _p;

        public MonochromeMenuRenderer(ThemePalette p) : base(new MonochromeColorTable(p))
        {
            _p = p;
            RoundedEdges = true;
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = e.Item.Enabled ? _p.TextPrimary : _p.TextMuted;
            base.OnRenderItemText(e);
        }

        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
        {
            SmoothingMode prev = e.Graphics.SmoothingMode;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            try
            {
                UiIcons.DrawCheck(e.Graphics, e.ImageRectangle, _p.TextStrong, 1.55f);
            }
            finally
            {
                e.Graphics.SmoothingMode = prev;
            }
        }
    }

    private sealed class MonochromeColorTable : ProfessionalColorTable
    {
        private readonly ThemePalette _p;

        public MonochromeColorTable(ThemePalette p)
        {
            _p = p;
            UseSystemColors = false;
        }

        public override Color ToolStripDropDownBackground => _p.HeaderBack;
        public override Color ImageMarginGradientBegin => _p.HeaderBack;
        public override Color ImageMarginGradientMiddle => _p.HeaderBack;
        public override Color ImageMarginGradientEnd => _p.HeaderBack;
        public override Color MenuBorder => _p.WindowBorder;
        public override Color MenuItemBorder => _p.RowSelectedBack;
        public override Color MenuItemSelected => _p.RowSelectedBack;
        public override Color MenuItemSelectedGradientBegin => _p.RowSelectedBack;
        public override Color MenuItemSelectedGradientEnd => _p.RowSelectedBack;
        public override Color SeparatorDark => _p.Divider;
        public override Color SeparatorLight => _p.Divider;
    }
}
