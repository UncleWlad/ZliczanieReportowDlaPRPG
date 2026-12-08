using System;
using System.IO;
using Microsoft.Win32;

namespace ZliczanieReportow.Services;

/// <summary>
/// Autostart przez rejestr (HKCU\...\Run) – bez plików .bat, bez uprawnień administratora.
/// </summary>
public static class Autostart
{
    public const string MinimizedArg = "--minimized";
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "ZliczanieReportow";

    public static bool IsEnabled
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue(ValueName) is string;
        }
    }

    public static void Enable()
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        key.SetValue(ValueName, $"\"{LauncherPath()}\" {MinimizedArg}");
    }

    public static void Disable()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
            key?.DeleteValue(ValueName, throwOnMissingValue: false);
        }
        catch { }
    }

    /// <summary>Po aktualizacji ścieżka mogła się zmienić – odświeżamy wpis, jeśli autostart jest włączony.</summary>
    public static void RefreshPathIfEnabled()
    {
        if (IsEnabled) Enable();
    }

    /// <summary>
    /// Velopack instaluje aplikację w %LOCALAPPDATA%\ZliczanieReportow\current\,
    /// a w folderze nadrzędnym trzyma stały plik startowy. Używamy go, żeby autostart
    /// zawsze uruchamiał najnowszą wersję.
    /// </summary>
    private static string LauncherPath()
    {
        string exe = Environment.ProcessPath ?? "";
        string? dir = Path.GetDirectoryName(exe);
        if (dir != null && string.Equals(Path.GetFileName(dir), "current", StringComparison.OrdinalIgnoreCase))
        {
            string? root = Path.GetDirectoryName(dir);
            if (root != null)
            {
                string stub = Path.Combine(root, Path.GetFileName(exe));
                if (File.Exists(stub)) return stub;
            }
        }
        return exe;
    }

    /// <summary>
    /// Sprząta po starej wersji w Pythonie: zatrzymuje jej watcher i usuwa .bat z Autostartu.
    /// Zwraca true, jeśli stary autostart był włączony (żeby przenieść to ustawienie).
    /// </summary>
    public static bool CleanUpLegacyPythonVersion()
    {
        bool hadLegacyAutostart = false;
        try
        {
            // Stary watcher kończy się sam, gdy zobaczy plik watcher.stop
            Directory.CreateDirectory(Database.Folder);
            string pidFile = Path.Combine(Database.Folder, "watcher.pid");
            if (File.Exists(pidFile))
                File.WriteAllText(Path.Combine(Database.Folder, "watcher.stop"), "stop");

            string startup = Environment.GetFolderPath(Environment.SpecialFolder.Startup);
            string bat = Path.Combine(startup, "ZliczanieReportow_watcher.bat");
            if (File.Exists(bat))
            {
                File.Delete(bat);
                hadLegacyAutostart = true;
            }
        }
        catch { }
        return hadLegacyAutostart;
    }
}
