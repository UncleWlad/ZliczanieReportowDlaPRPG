using System;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using ZliczanieReportow.Services;
using Forms = System.Windows.Forms;

namespace ZliczanieReportow;

public partial class MainWindow : Window
{
    private const string DefaultLogFolder = @"C:\Program Files (x86)\MTA San Andreas 1.6\MTA\logs";
    private static readonly TimeSpan ScanInterval = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan UpdateCheckInterval = TimeSpan.FromHours(2);
    private static readonly TimeSpan AdminRefreshInterval = TimeSpan.FromHours(6);

    private readonly LogScanner _scanner = new();
    private readonly Updater _updater = new();
    private readonly AdminList _admins = new();
    private readonly DispatcherTimer _scanTimer = new() { Interval = ScanInterval };
    private readonly DispatcherTimer _updateTimer = new() { Interval = UpdateCheckInterval };
    private readonly Forms.NotifyIcon _tray;

    private string _nick = "";
    private string _folder = "";
    private bool _scanning;
    private bool _exiting;
    private bool _trayHintShown;
    private int _hiddenTicks;
    private string? _notifiedVersion;
    private WeekRow[] _rows = Array.Empty<WeekRow>();

    public MainWindow()
    {
        InitializeComponent();
        HeaderVersion.Text = $"{AppInfo.Name}  •  v{AppInfo.Version}";
        Title = $"{AppInfo.Name} | ProjectRPG  v{AppInfo.Version}";

        // Ustawienia (ta sama baza co stara wersja)
        _nick = Database.GetSetting("nick");
        _folder = Database.GetSetting("log_folder", DefaultLogFolder);
        NickBox.Text = _nick;
        FolderBox.Text = _folder;
        UpdateAdminStatus();

        // Przejście ze starej wersji w Pythonie
        if (Autostart.CleanUpLegacyPythonVersion())
            Autostart.Enable();
        Autostart.RefreshPathIfEnabled();
        RefreshAutostartButton();

        _tray = CreateTrayIcon();
        SingleInstance.ListenForShowRequests(() => Dispatcher.Invoke(ShowFromTray));

        _scanTimer.Tick += async (_, _) =>
        {
            await ScanAsync();
            // Gdy okno jest schowane: co ~5 minut oddajemy nieużywaną pamięć systemowi
            if (IsHiddenOrMinimized && ++_hiddenTicks % 60 == 0) TrimMemory();
        };
        _scanTimer.Start();
        _updateTimer.Tick += async (_, _) =>
        {
            await CheckForUpdatesAsync(manual: false);
            if (_admins.UpdatedAt == null || DateTime.Now - _admins.UpdatedAt > AdminRefreshInterval)
                await RefreshAdminsAsync(manual: false);
        };
        _updateTimer.Start();

        Loaded += (_, _) => EnableDarkTitleBar();

        // Zminimalizowanie (przycisk „–”) też zwalnia pamięć
        StateChanged += (_, _) =>
        {
            if (WindowState == WindowState.Minimized)
                _ = Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(TrimMemory));
        };

        // Pierwszy skan i sprawdzenie aktualizacji zaraz po starcie
        _ = StartupAsync();
    }

    private async Task StartupAsync()
    {
        RefreshTable();
        await ScanAsync();
        RefreshTable(); // pierwszy skan mógł uzupełnić nicki w starych wpisach
        if (_admins.UpdatedAt == null || DateTime.Now - _admins.UpdatedAt > AdminRefreshInterval)
            await RefreshAdminsAsync(manual: false);
        await Task.Delay(3000);
        await CheckForUpdatesAsync(manual: false);
        if (IsHiddenOrMinimized) TrimMemory(); // start z autostartu – od razu do zasobnika
    }

    // ==================== SKANOWANIE ====================

    private async Task<int> ScanAsync()
    {
        if (_scanning) return 0;
        _scanning = true;
        try
        {
            string nick = _nick, folder = _folder;
            if (string.IsNullOrWhiteSpace(nick))
            {
                SetWatcherStatus("● wpisz nick", "Off");
                return 0;
            }
            if (!Directory.Exists(folder))
            {
                SetWatcherStatus("● nie znaleziono folderu logów", "Off");
                return 0;
            }

            var (added, teamAdded) = await Task.Run(() =>
            {
                var (mine, team) = _scanner.Scan(folder, nick);
                return (Database.AddReports(mine), Database.AddTeamReports(team));
            });
            SetWatcherStatus("● liczy w tle", "On");
            LastScan.Text = DateTime.Now.ToString("HH:mm:ss");
            if (added > 0 || teamAdded > 0) RefreshTable();
            else UpdateCountdown();
            return added;
        }
        catch (Exception ex)
        {
            SetWatcherStatus("● błąd: " + ex.Message, "Off");
            return 0;
        }
        finally
        {
            _scanning = false;
        }
    }

    private void RefreshTable()
    {
        var reports = Database.LoadReports();
        _rows = WeekStats.Build(reports, _admins.IsAdmin).ToArray();
        WeeksGrid.ItemsSource = _rows;

        var current = _rows.FirstOrDefault(r => r.IsCurrent);
        TileWeekTotal.Text = (current?.Total ?? 0).ToString();
        TileWeekAccepted.Text = (current?.Accepted ?? 0).ToString();
        TileWeekRejected.Text = (current?.Rejected ?? 0).ToString();

        UpdateShare();

        int acc = _rows.Sum(r => r.Accepted), rej = _rows.Sum(r => r.Rejected);
        int weeks = _rows.Count(r => r.Total > 0);
        TotalsText.Text = $"Wszystkie: przyjął {acc}  •  odrzucił {rej}  •  razem {acc + rej}  •  tygodni: {weeks}";
        UpdateCountdown();
    }

    /// <summary>Mój udział w przyjętych reportach całej administracji w bieżącym tygodniu.</summary>
    private void UpdateShare()
    {
        var team = Database.LoadTeamReports(WeekStats.WeekStart(DateTime.Now))
            .Where(r => !_admins.IsAdmin(r.Target))
            .ToList();
        int mine = team.Count(r => string.Equals(r.Admin, _nick, StringComparison.OrdinalIgnoreCase));
        if (team.Count == 0)
        {
            TileShare.Text = "—";
            TileShareSub.Text = "brak danych w tym tygodniu";
        }
        else
        {
            TileShare.Text = $"{100.0 * mine / team.Count:0}%";
            TileShareSub.Text = $"{mine} z {team.Count} przyjętych";
        }
    }

    private void UpdateCountdown()
    {
        var left = WeekStats.WeekStart(DateTime.Now).AddDays(7) - DateTime.Now;
        TileCountdown.Text = left.TotalHours >= 24 ? $"{left.Days} d {left.Hours} h" : $"{left.Hours} h {left.Minutes} min";

        // Nowy tydzień się zaczął – przebuduj tabelę, żeby "obecny" przeskoczył
        var top = _rows.FirstOrDefault(r => r.IsCurrent);
        if (top != null && top.Start != WeekStats.WeekStart(DateTime.Now))
            RefreshTable();
    }

    private void SetWatcherStatus(string text, string brushKey)
    {
        WatcherStatus.Text = text;
        WatcherStatus.Foreground = (Brush)FindResource(brushKey);
    }

    // ==================== USTAWIENIA ====================

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        string nick = NickBox.Text.Trim();
        string folder = FolderBox.Text.Trim();
        if (nick.Length == 0)
        {
            Info("Brak nicku", "Wpisz swój nick dokładnie tak jak w grze (wielkość liter ma znaczenie).");
            return;
        }
        if (!Directory.Exists(folder))
        {
            Info("Brak folderu", "Nie znaleziono folderu z logami. Kliknij „Wybierz…” i wskaż folder MTA\\logs.");
            return;
        }

        Database.SetSetting("nick", nick);
        Database.SetSetting("log_folder", folder);
        while (_scanning) await Task.Delay(100); // poczekaj, aż skończy się skan w tle
        _nick = nick;
        _folder = folder;
        _scanner.Reset(); // pełny skan wszystkich logów od początku

        int added = await ScanAsync();
        RefreshTable();
        Info("Zapisano", added > 0
            ? $"Ustawienia zapisane.\nZnaleziono i dodano {added} nowych reportów."
            : "Ustawienia zapisane.\nNie znaleziono nowych reportów w logach.");
    }

    private void ChooseFolder_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog
        {
            Title = "Wybierz folder z logami MTA",
            InitialDirectory = Directory.Exists(FolderBox.Text) ? FolderBox.Text : ""
        };
        if (dlg.ShowDialog(this) == true)
            FolderBox.Text = dlg.FolderName;
    }

    private void Autostart_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (Autostart.IsEnabled) Autostart.Disable();
            else Autostart.Enable();
        }
        catch (Exception ex)
        {
            Info("Autostart", "Nie udało się zmienić autostartu:\n" + ex.Message);
        }
        RefreshAutostartButton();
    }

    private void RefreshAutostartButton()
    {
        bool on = Autostart.IsEnabled;
        AutostartButton.Content = on ? "● włączony" : "● wyłączony";
        AutostartButton.Foreground = (Brush)FindResource(on ? "On" : "Off");
    }

    // ==================== ADMINISTRACJA ====================

    private async Task RefreshAdminsAsync(bool manual)
    {
        RefreshAdminsButton.IsEnabled = false;
        try
        {
            int count = await _admins.RefreshAsync();
            RefreshTable();
            if (manual) Info("Administracja", $"Pobrano listę z forum: {count} osób.");
        }
        catch (Exception ex)
        {
            if (manual)
                Info("Administracja", "Nie udało się pobrać listy z forum:\n" + ex.Message +
                                      "\n\nAplikacja dalej używa ostatnio zapisanej listy.");
        }
        finally
        {
            RefreshAdminsButton.IsEnabled = true;
            UpdateAdminStatus();
        }
    }

    private async void RefreshAdmins_Click(object sender, RoutedEventArgs e) => await RefreshAdminsAsync(manual: true);

    private void UpdateAdminStatus()
    {
        AdminStatus.Text = _admins.UpdatedAt == null
            ? "jeszcze nie pobrano"
            : $"{_admins.ForumCount} osób  •  odświeżono {_admins.UpdatedAt:dd.MM HH:mm}";
        AdminStatus.Foreground = (Brush)FindResource(_admins.UpdatedAt == null ? "Off" : "Text");
    }

    // ==================== AKTUALIZACJE ====================

    private async Task CheckForUpdatesAsync(bool manual)
    {
        if (!_updater.IsInstalled)
        {
            if (manual)
                Info("Aktualizacje", "Aplikacja jest uruchomiona w trybie deweloperskim (nie z instalatora).\n" +
                                     "Aktualizacje działają tylko w wersji zainstalowanej przez Setup.exe.");
            return;
        }

        CheckUpdatesButton.IsEnabled = false;
        try
        {
            string? version = await _updater.CheckAsync();
            if (version == null)
            {
                if (manual) Info("Aktualizacje", $"Masz najnowszą wersję ({AppInfo.Version}).");
                return;
            }

            UpdateTitle.Text = $"Dostępna nowa wersja {version}  (masz {AppInfo.Version})";
            UpdateNotes.Text = CleanNotes(_updater.PendingNotes);
            UpdateBanner.Visibility = Visibility.Visible;

            // Powiadomienie w zasobniku, gdy okno jest schowane (tylko raz na wersję)
            if (_notifiedVersion != version && !IsVisible)
            {
                _tray.ShowBalloonTip(8000, "Dostępna aktualizacja",
                    $"Zliczanie Reportów {version} – kliknij, żeby zaktualizować.", Forms.ToolTipIcon.Info);
            }
            _notifiedVersion = version;
        }
        catch (Exception ex)
        {
            if (manual) Info("Aktualizacje", "Nie udało się sprawdzić aktualizacji:\n" + ex.Message);
        }
        finally
        {
            CheckUpdatesButton.IsEnabled = true;
        }
    }

    private async void UpdateButton_Click(object sender, RoutedEventArgs e)
    {
        UpdateButton.IsEnabled = false;
        UpdateButton.Content = "Pobieranie…";
        UpdateProgress.Visibility = Visibility.Visible;
        try
        {
            _scanTimer.Stop();
            await _updater.DownloadAndRestartAsync(p => Dispatcher.Invoke(() => UpdateProgress.Value = p));
            // ApplyUpdatesAndRestart zamyka aplikację – chowamy ikonę, żeby nie zostało "widmo" w zasobniku
            _tray.Visible = false;
        }
        catch (Exception ex)
        {
            _scanTimer.Start();
            UpdateButton.IsEnabled = true;
            UpdateButton.Content = "Spróbuj ponownie";
            UpdateProgress.Visibility = Visibility.Collapsed;
            Info("Aktualizacja", "Nie udało się zaktualizować:\n" + ex.Message);
        }
    }

    private async void CheckUpdates_Click(object sender, RoutedEventArgs e) => await CheckForUpdatesAsync(manual: true);

    private static string CleanNotes(string? markdown)
    {
        if (string.IsNullOrWhiteSpace(markdown)) return "Kliknij „Aktualizuj teraz” – aplikacja sama się pobierze i uruchomi ponownie.";
        var lines = markdown.Split('\n')
            .Select(l => l.Trim().TrimStart('#', '*', '-', ' '))
            .Where(l => l.Length > 0);
        return string.Join("  •  ", lines);
    }

    // ==================== ZASOBNIK (TRAY) ====================

    private Forms.NotifyIcon CreateTrayIcon()
    {
        var icon = new Forms.NotifyIcon
        {
            Text = AppInfo.Name,
            Icon = System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!) ?? System.Drawing.SystemIcons.Application,
            Visible = true,
            ContextMenuStrip = new Forms.ContextMenuStrip()
        };
        icon.ContextMenuStrip.Items.Add("Pokaż", null, (_, _) => ShowFromTray());
        icon.ContextMenuStrip.Items.Add("Sprawdź aktualizacje", null, async (_, _) => { ShowFromTray(); await CheckForUpdatesAsync(true); });
        icon.ContextMenuStrip.Items.Add(new Forms.ToolStripSeparator());
        icon.ContextMenuStrip.Items.Add("Zamknij całkowicie", null, (_, _) => ExitApp());
        // Jedno kliknięcie lewym przyciskiem pokazuje okno (prawy przycisk = menu)
        icon.MouseClick += (_, e) =>
        {
            if (e.Button == Forms.MouseButtons.Left) ShowFromTray();
        };
        icon.BalloonTipClicked += (_, _) => ShowFromTray();
        return icon;
    }

    private bool IsHiddenOrMinimized => !IsVisible || WindowState == WindowState.Minimized;

    private void ShowFromTray()
    {
        Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        RefreshTable();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_exiting)
        {
            // Krzyżyk chowa okno – liczenie działa dalej w tle
            e.Cancel = true;
            Hide();
            _ = Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(TrimMemory));
            if (!_trayHintShown)
            {
                _tray.ShowBalloonTip(4000, AppInfo.Name,
                    "Aplikacja dalej liczy reporty w tle. Ikona jest obok zegara.", Forms.ToolTipIcon.Info);
                _trayHintShown = true;
            }
            return;
        }
        base.OnClosing(e);
    }

    private void ExitApp()
    {
        _exiting = true;
        _tray.Visible = false;
        _tray.Dispose();
        Application.Current.Shutdown();
    }

    // ==================== DROBIAZGI ====================

    private void Info(string title, string message)
    {
        if (IsVisible)
            MessageBox.Show(this, message, title, MessageBoxButton.OK, MessageBoxImage.Information);
        else
            MessageBox.Show(message, title, MessageBoxButton.OK, MessageBoxImage.Information);
    }

    [DllImport("kernel32.dll")]
    private static extern bool SetProcessWorkingSetSize(IntPtr process, nint min, nint max);

    /// <summary>
    /// Sprząta pamięć i oddaje ją systemowi. Wywoływane, gdy okno jest schowane –
    /// wtedy aplikacja potrzebuje tylko licznika w tle.
    /// </summary>
    private static void TrimMemory()
    {
        try
        {
            GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
            GC.WaitForPendingFinalizers();
            GC.Collect();
            using var me = System.Diagnostics.Process.GetCurrentProcess();
            SetProcessWorkingSetSize(me.Handle, -1, -1);
        }
        catch { }
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    /// <summary>Ciemny pasek tytułu w Windows 10/11.</summary>
    private void EnableDarkTitleBar()
    {
        try
        {
            int on = 1;
            DwmSetWindowAttribute(new WindowInteropHelper(this).Handle, 20, ref on, sizeof(int));
        }
        catch { }
    }
}
