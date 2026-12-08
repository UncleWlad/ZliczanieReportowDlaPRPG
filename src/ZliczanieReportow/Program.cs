using System;
using System.Linq;
using System.Threading;
using Velopack;
using ZliczanieReportow.Services;

namespace ZliczanieReportow;

public static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        // MUSI być pierwsze – obsługuje instalację, aktualizację i odinstalowanie.
        VelopackApp.Build()
            .OnBeforeUninstallFastCallback(_ => Autostart.Disable())
            .Run();

        // Tylko jedna kopia aplikacji naraz. Druga kopia każe pierwszej pokazać okno i kończy się.
        using var mutex = new Mutex(true, SingleInstance.MutexName, out bool isFirst);
        if (!isFirst)
        {
            SingleInstance.SignalShowExisting();
            return;
        }

        var app = new App
        {
            StartMinimized = args.Contains(Autostart.MinimizedArg)
        };
        app.InitializeComponent();
        app.Run();
    }
}
