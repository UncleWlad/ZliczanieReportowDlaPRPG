using System;
using System.Collections.Generic;
using System.Linq;

namespace ZliczanieReportow.Services;

public record WeekRow(DateTime Start, int Accepted, int Rejected, bool IsCurrent)
{
    public int Total => Accepted + Rejected;
    public string Label => $"{Start:yyyy-MM-dd HH:mm}  →  {Start.AddDays(7):yyyy-MM-dd HH:mm}" + (IsCurrent ? "   (obecny)" : "");
}

public static class WeekStats
{
    /// <summary>Tydzień liczony od piątku 17:30 do następnego piątku 17:30.</summary>
    public static DateTime WeekStart(DateTime dt)
    {
        int daysSinceFriday = ((int)dt.DayOfWeek - (int)DayOfWeek.Friday + 7) % 7;
        var friday = dt.Date.AddDays(-daysSinceFriday).AddHours(17).AddMinutes(30);
        if (dt < friday) friday = friday.AddDays(-7);
        return friday;
    }

    public static List<WeekRow> Build(IEnumerable<Report> reports, Func<string?, bool> isAdmin)
    {
        var current = WeekStart(DateTime.Now);
        // Reporty na członków administracji w ogóle nie są liczone
        var rows = reports
            .Where(r => !isAdmin(r.Target))
            .GroupBy(r => WeekStart(r.Timestamp))
            .Select(g => new WeekRow(g.Key, g.Count(r => r.Accepted), g.Count(r => !r.Accepted), g.Key == current))
            .ToList();

        // Obecny tydzień zawsze na górze, nawet gdy jeszcze nie ma w nim reportów.
        if (rows.All(r => r.Start != current))
            rows.Add(new WeekRow(current, 0, 0, true));

        return rows.OrderByDescending(r => r.Start).ToList();
    }
}
