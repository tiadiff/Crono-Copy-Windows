using System;
using System.Windows.Forms;
using Microsoft.Win32;

namespace CronoCopy;

public static class StartupManager
{
    private const string RunRegistryPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string AppValueName = "CronoCopy";

    private static string GetLaunchCommand()
    {
        string exePath = Environment.ProcessPath ?? Application.ExecutablePath;
        return $"\"{exePath}\"";
    }

    public static bool IsEnabled()
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RunRegistryPath, writable: false);
            string? value = key?.GetValue(AppValueName) as string;
            return !string.IsNullOrWhiteSpace(value);
        }
        catch
        {
            return false;
        }
    }

    public static bool SetEnabled(bool enabled)
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RunRegistryPath, writable: true);
            if (key == null)
                return false;

            if (enabled)
            {
                key.SetValue(AppValueName, GetLaunchCommand(), RegistryValueKind.String);
            }
            else
            {
                key.DeleteValue(AppValueName, throwOnMissingValue: false);
            }

            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Ensures the startup path stays accurate if the user moved CronoCopy.exe while auto-start was enabled.
    /// </summary>
    public static void RefreshPathIfEnabled()
    {
        if (IsEnabled())
        {
            SetEnabled(true);
        }
    }
}
