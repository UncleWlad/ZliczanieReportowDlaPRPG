using System.Windows;

namespace ZliczanieReportow;

public partial class App : Application
{
    /// <summary>Uruchomienie z autostartu – od razu do zasobnika, bez okna.</summary>
    public bool StartMinimized { get; init; }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var window = new MainWindow();
        MainWindow = window;
        if (!StartMinimized)
            window.Show();
    }
}
