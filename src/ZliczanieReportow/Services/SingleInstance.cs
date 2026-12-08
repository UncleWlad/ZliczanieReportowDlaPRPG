using System;
using System.Threading;

namespace ZliczanieReportow.Services;

/// <summary>Pilnuje, żeby działała tylko jedna kopia aplikacji (np. autostart + ręczne kliknięcie).</summary>
public static class SingleInstance
{
    public const string MutexName = @"Local\ZliczanieReportow_SingleInstance";
    private const string EventName = @"Local\ZliczanieReportow_Show";

    public static void SignalShowExisting()
    {
        try
        {
            using var ev = EventWaitHandle.OpenExisting(EventName);
            ev.Set();
        }
        catch { }
    }

    /// <summary>Wywołuje <paramref name="onShowRequested"/>, gdy ktoś uruchomi aplikację drugi raz.</summary>
    public static void ListenForShowRequests(Action onShowRequested)
    {
        var ev = new EventWaitHandle(false, EventResetMode.AutoReset, EventName);
        var thread = new Thread(() =>
        {
            while (ev.WaitOne())
                onShowRequested();
        })
        { IsBackground = true, Name = "SingleInstanceListener" };
        thread.Start();
    }
}
