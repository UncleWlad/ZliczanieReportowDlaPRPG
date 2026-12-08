using System;
using System.Threading.Tasks;
using Velopack;
using Velopack.Sources;

namespace ZliczanieReportow.Services;

/// <summary>
/// Aktualizacje przez GitHub Releases (Velopack): sprawdza, pobiera i podmienia aplikację.
/// </summary>
public sealed class Updater
{
    private readonly UpdateManager? _manager;
    private UpdateInfo? _pending;

    public Updater()
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(AppInfo.GitHubRepo))
                _manager = new UpdateManager(new GithubSource(AppInfo.GitHubRepo, null, false));
        }
        catch
        {
            _manager = null;
        }
    }

    /// <summary>
    /// False, gdy aplikacja jest uruchomiona z Visual Studio / folderu bin, a nie z instalatora.
    /// Aktualizacje działają tylko w wersji zainstalowanej przez Setup.exe.
    /// </summary>
    public bool IsInstalled => _manager?.IsInstalled ?? false;

    public string? PendingVersion => _pending?.TargetFullRelease.Version.ToString();

    public string? PendingNotes => _pending?.TargetFullRelease.NotesMarkdown;

    /// <summary>Zwraca numer nowej wersji albo null, jeśli jesteś na bieżąco.</summary>
    public async Task<string?> CheckAsync()
    {
        if (_manager == null || !IsInstalled) return null;
        _pending = await _manager.CheckForUpdatesAsync();
        return PendingVersion;
    }

    /// <summary>Pobiera aktualizację (z postępem 0–100), instaluje i uruchamia aplikację ponownie.</summary>
    public async Task DownloadAndRestartAsync(Action<int> progress)
    {
        if (_manager == null || _pending == null) return;
        await _manager.DownloadUpdatesAsync(_pending, progress);
        _manager.ApplyUpdatesAndRestart(_pending);
    }
}
