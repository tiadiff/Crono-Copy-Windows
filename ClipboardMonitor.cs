using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace CronoCopy
{
    public class ClipboardMonitor : Form
    {
        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool AddClipboardFormatListener(IntPtr hwnd);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool RemoveClipboardFormatListener(IntPtr hwnd);

        private const int WM_CLIPBOARDUPDATE = 0x031D;

        public event EventHandler<string>? ClipboardChanged;

        public ClipboardMonitor()
        {
            // Make the form invisible
            this.Text = "CronoCopy Clipboard Monitor";
            this.WindowState = FormWindowState.Minimized;
            this.ShowInTaskbar = false;
            this.Visible = false;

            // Register for clipboard events
            AddClipboardFormatListener(this.Handle);
        }

        protected override void SetVisibleCore(bool value)
        {
            // Ensure the window never becomes visible
            base.SetVisibleCore(false);
        }

        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);

            if (m.Msg == WM_CLIPBOARDUPDATE)
            {
                // Delay slightly to ensure clipboard is ready to be read
                System.Threading.Tasks.Task.Delay(100).ContinueWith(_ =>
                {
                    string text = string.Empty;
                    bool hasText = false;
                    
                    this.Invoke((MethodInvoker)delegate
                    {
                        try
                        {
                            if (Clipboard.ContainsText())
                            {
                                text = Clipboard.GetText();
                                hasText = !string.IsNullOrWhiteSpace(text);
                            }
                        }
                        catch
                        {
                            // Ignore clipboard access exceptions (e.g. locked by another process)
                        }
                    });

                    if (hasText)
                    {
                        this.Invoke((MethodInvoker)delegate
                        {
                            ClipboardChanged?.Invoke(this, text);
                        });
                    }
                });
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                RemoveClipboardFormatListener(this.Handle);
            }
            base.Dispose(disposing);
        }
    }
}
