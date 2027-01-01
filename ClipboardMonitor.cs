using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace CronoCopy;

public sealed record ClipboardImagePayload(byte[] PngBytes, int Width, int Height);

public class ClipboardMonitor : Form
{
    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AddClipboardFormatListener(IntPtr hwnd);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RemoveClipboardFormatListener(IntPtr hwnd);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    private const int WM_CLIPBOARDUPDATE = 0x031D;
    private const int WM_HOTKEY = 0x0312;

    private const int HotkeyId = 0xCC01;
    private const uint MOD_CONTROL = 0x0002;
    private const uint MOD_SHIFT = 0x0004;
    private const uint MOD_NOREPEAT = 0x4000;

    private long _updateSeq;

    public bool IsHotkeyRegistered { get; private set; }

    public event EventHandler<string>? ClipboardChanged;
    public event EventHandler<ClipboardImagePayload>? ClipboardImageChanged;
    public event EventHandler? HotkeyPressed;

    public ClipboardMonitor()
    {
        Text = "CronoCopy Clipboard Monitor";
        WindowState = FormWindowState.Minimized;
        ShowInTaskbar = false;
        Visible = false;

        AddClipboardFormatListener(Handle);
        IsHotkeyRegistered = RegisterHotKey(
            Handle,
            HotkeyId,
            MOD_CONTROL | MOD_SHIFT | MOD_NOREPEAT,
            (uint)Keys.V);
    }

    protected override void SetVisibleCore(bool value)
    {
        // Ensure this message-only window never becomes visible
        base.SetVisibleCore(false);
    }

    protected override void WndProc(ref Message m)
    {
        base.WndProc(ref m);

        if (m.Msg == WM_HOTKEY && m.WParam.ToInt32() == HotkeyId)
        {
            HotkeyPressed?.Invoke(this, EventArgs.Empty);
            return;
        }

        if (m.Msg == WM_CLIPBOARDUPDATE)
        {
            long seq = ++_updateSeq;
            _ = ReadClipboardAsync(seq);
        }
    }

    private async Task ReadClipboardAsync(long seq)
    {
        // Coalesce burst updates (e.g. Snipping Tool flushing formats) and retry if briefly locked
        for (int attempt = 0; attempt < 4; attempt++)
        {
            await Task.Delay(attempt == 0 ? 90 : 80).ConfigureAwait(true);

            if (IsDisposed || !IsHandleCreated || seq != _updateSeq)
                return;

            try
            {
                // Check Unicode text FIRST so Excel/Word rich copies remain text instead of bitmaps
                if (Clipboard.ContainsText(TextDataFormat.UnicodeText))
                {
                    string text = Clipboard.GetText(TextDataFormat.UnicodeText);
                    if (!string.IsNullOrWhiteSpace(text))
                    {
                        ClipboardChanged?.Invoke(this, text);
                        return;
                    }
                }

                // Prefer native lossless "PNG" clipboard stream (Snipping Tool, browsers, Figma, etc.)
                if (Clipboard.ContainsData("PNG") &&
                    Clipboard.TryGetData<MemoryStream>("PNG", out MemoryStream? pngStream) &&
                    pngStream != null &&
                    pngStream.Length > 0)
                {
                    byte[] pngBytes = pngStream.ToArray();
                    (int w, int h) = await Task.Run(() => InspectImageDimensions(pngBytes)).ConfigureAwait(true);
                    if (w > 0 && h > 0 && !IsDisposed && seq == _updateSeq)
                    {
                        ClipboardImageChanged?.Invoke(this, new ClipboardImagePayload(pngBytes, w, h));
                    }
                    return;
                }

                // Fallback to standard DIB / Bitmap clipboard image
                if (Clipboard.ContainsImage())
                {
                    using Image? img = Clipboard.GetImage();
                    if (img != null && img.Width > 0 && img.Height > 0)
                    {
                        // Clone on UI thread, encode to PNG off the UI thread for zero input lag
                        Bitmap detached = new Bitmap(img);
                        ClipboardImagePayload? payload = await Task.Run(() =>
                        {
                            using (detached)
                            using (var ms = new MemoryStream())
                            {
                                detached.Save(ms, ImageFormat.Png);
                                return new ClipboardImagePayload(ms.ToArray(), detached.Width, detached.Height);
                            }
                        }).ConfigureAwait(true);

                        if (payload != null && payload.PngBytes.Length > 0 && !IsDisposed && seq == _updateSeq)
                        {
                            ClipboardImageChanged?.Invoke(this, payload);
                        }
                        return;
                    }
                }

                return;
            }
            catch
            {
                // Retry if clipboard is temporarily locked by another process
            }
        }
    }

    private static (int Width, int Height) InspectImageDimensions(byte[] pngBytes)
    {
        try
        {
            using var ms = new MemoryStream(pngBytes);
            using var img = Image.FromStream(ms, useEmbeddedColorManagement: false, validateImageData: false);
            return (img.Width, img.Height);
        }
        catch
        {
            return (0, 0);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && IsHandleCreated)
        {
            if (IsHotkeyRegistered)
            {
                UnregisterHotKey(Handle, HotkeyId);
                IsHotkeyRegistered = false;
            }
            RemoveClipboardFormatListener(Handle);
        }

        base.Dispose(disposing);
    }
}
