using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace CronoCopy
{
    public class TrayApplicationContext : ApplicationContext
    {
        private NotifyIcon trayIcon;
        private ContextMenuStrip contextMenu;
        private ClipboardMonitor clipboardMonitor;
        private List<string> history;
        private const int MaxHistoryItems = 15;
        private const int MaxDisplayLength = 50;

        private ToolStripMenuItem clearMenuItem;
        private ToolStripMenuItem exitMenuItem;
        
        // Flag to prevent re-adding text we just copied ourselves
        private string? ignoreNextClipboardUpdate = null;

        public TrayApplicationContext()
        {
            history = new List<string>();

            // Initialize Context Menu
            contextMenu = new ContextMenuStrip();
            
            clearMenuItem = new ToolStripMenuItem("Clear History", null, ClearHistory_Click);
            exitMenuItem = new ToolStripMenuItem("Exit", null, Exit_Click);

            UpdateContextMenu();

            // Initialize Tray Icon
            trayIcon = new NotifyIcon()
            {
                // The icon is beside the program, whatever folder it is started from
                Icon = new Icon(Path.Combine(AppContext.BaseDirectory, "icon.ico")),
                ContextMenuStrip = contextMenu,
                Visible = true,
                Text = "Crono-Copy"
            };

            // Initialize Clipboard Monitor
            clipboardMonitor = new ClipboardMonitor();
            clipboardMonitor.ClipboardChanged += ClipboardMonitor_ClipboardChanged;
        }

        private void ClipboardMonitor_ClipboardChanged(object? sender, string text)
        {
            if (text == ignoreNextClipboardUpdate)
            {
                ignoreNextClipboardUpdate = null;
                return;
            }

            // Remove if already exists so we can move it to the top
            history.Remove(text);
            
            history.Insert(0, text);

            if (history.Count > MaxHistoryItems)
            {
                history.RemoveAt(history.Count - 1);
            }

            UpdateContextMenu();
        }

        private void UpdateContextMenu()
        {
            contextMenu.Items.Clear();

            if (history.Count == 0)
            {
                var emptyItem = new ToolStripMenuItem("History is empty");
                emptyItem.Enabled = false;
                contextMenu.Items.Add(emptyItem);
            }
            else
            {
                foreach (var itemText in history)
                {
                    string displayText = itemText.Replace("\r", "").Replace("\n", " ");
                    if (displayText.Length > MaxDisplayLength)
                    {
                        displayText = displayText.Substring(0, MaxDisplayLength) + "...";
                    }

                    var menuItem = new ToolStripMenuItem(displayText);
                    menuItem.Tag = itemText; // Store full text in Tag
                    menuItem.Click += HistoryItem_Click;
                    contextMenu.Items.Add(menuItem);
                }
            }

            contextMenu.Items.Add(new ToolStripSeparator());
            contextMenu.Items.Add(clearMenuItem);
            contextMenu.Items.Add(exitMenuItem);
        }

        private void HistoryItem_Click(object? sender, EventArgs e)
        {
            if (sender is ToolStripMenuItem menuItem && menuItem.Tag is string textToCopy)
            {
                ignoreNextClipboardUpdate = textToCopy;
                
                try
                {
                    Clipboard.SetText(textToCopy);
                }
                catch (Exception)
                {
                    // Ignore clipboard exceptions (e.g. if locked by another app)
                }
                
                // Move item to the top of the history list
                history.Remove(textToCopy);
                history.Insert(0, textToCopy);
                UpdateContextMenu();
            }
        }

        private void ClearHistory_Click(object? sender, EventArgs e)
        {
            history.Clear();
            UpdateContextMenu();
        }

        private void Exit_Click(object? sender, EventArgs e)
        {
            // Hide tray icon, otherwise it will remain open until user mouses over it
            trayIcon.Visible = false;
            clipboardMonitor.Dispose();
            Application.Exit();
        }
    }
}
