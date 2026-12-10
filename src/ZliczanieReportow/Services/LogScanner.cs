using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace ZliczanieReportow.Services;

/// <summary>
/// Czyta logi MTA przyrostowo: pamięta, ile bajtów każdego pliku już przeczytał,
/// więc co 5 sekund czyta tylko nowe linijki (a nie cały plik od nowa).
/// </summary>
public sealed class LogScanner
{
    private static readonly Regex TimestampRe =
        new(@"\[(\d{4}-\d{2}-\d{2})\s+(\d{2}:\d{2}:\d{2})\]", RegexOptions.Compiled);

    // R> Jahowski przyjął zgłoszenie na Grzesiek1 (cl) (1724909)
    private static readonly Regex TeamRe =
        new(@"R> (\S+) przyjął zgłoszenie na (\S+)", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private readonly Dictionary<string, long> _offsets = new(StringComparer.OrdinalIgnoreCase);
    private string _nick = "";
    private string _folder = "";

    /// <summary>Zapomina pozycje w plikach – następny skan przeczyta wszystkie logi od początku.</summary>
    public void Reset() => _offsets.Clear();

    /// <summary>
    /// Zwraca Twoje reporty (przyjęte i odrzucone) oraz wszystkie przyjęte reporty całej administracji
    /// widoczne w logach (do liczenia Twojego udziału w %).
    /// </summary>
    public (List<Report> Mine, List<TeamReport> Team) Scan(string folder, string nick)
    {
        var found = new List<Report>();
        var team = new List<TeamReport>();
        nick = nick.Trim();
        if (nick.Length == 0 || !Directory.Exists(folder))
            return (found, team);

        // Zmiana nicku lub folderu = czytamy wszystko od nowa.
        if (nick != _nick || !string.Equals(folder, _folder, StringComparison.OrdinalIgnoreCase))
        {
            _offsets.Clear();
            _nick = nick;
            _folder = folder;
        }

        string phraseAccepted = $"R> {nick} przyjął zgłoszenie";
        string phraseRejected = $"R> {nick} odrzucił zgłoszenie";
        // Przykład: R> UncleWlad przyjął zgłoszenie na palcufkarz (cl) (1725331)
        var targetRe = new Regex(@"zgłoszenie na (\S+)", RegexOptions.CultureInvariant);

        IEnumerable<string> files;
        try
        {
            files = Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories);
        }
        catch
        {
            return (found, team);
        }

        foreach (var path in files)
        {
            if (!IsLogFile(Path.GetFileName(path)))
                continue;
            try
            {
                ReadNewLines(path, line =>
                {
                    // Przyjęte reporty wszystkich członków administracji
                    if (line.Contains(" przyjął zgłoszenie na ", StringComparison.Ordinal))
                    {
                        var tm = TeamRe.Match(line);
                        var tsm = TimestampRe.Match(line);
                        if (tm.Success && tsm.Success && DateTime.TryParseExact(
                                $"{tsm.Groups[1].Value} {tsm.Groups[2].Value}", "yyyy-MM-dd HH:mm:ss",
                                CultureInfo.InvariantCulture, DateTimeStyles.None, out var tts))
                        {
                            team.Add(new TeamReport(tts, tm.Groups[1].Value, tm.Groups[2].Value));
                        }
                    }

                    bool accepted = line.Contains(phraseAccepted, StringComparison.Ordinal);
                    bool rejected = !accepted && line.Contains(phraseRejected, StringComparison.Ordinal);
                    if (!accepted && !rejected) return;

                    var m = TimestampRe.Match(line);
                    if (!m.Success) return;
                    if (DateTime.TryParseExact($"{m.Groups[1].Value} {m.Groups[2].Value}", "yyyy-MM-dd HH:mm:ss",
                            CultureInfo.InvariantCulture, DateTimeStyles.None, out var ts))
                    {
                        var t = targetRe.Match(line);
                        found.Add(new Report(ts, accepted, t.Success ? t.Groups[1].Value : null));
                    }
                });
            }
            catch
            {
                // plik zablokowany / usunięty w trakcie – spróbujemy przy następnym skanie
            }
        }
        return (found, team);
    }

    private void ReadNewLines(string path, Action<string> onLine)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete);

        long length = fs.Length;
        _offsets.TryGetValue(path, out long offset);
        if (length < offset) offset = 0;      // plik został wyczyszczony / podmieniony (rotacja logów)
        if (length == offset) return;         // nic nowego

        fs.Seek(offset, SeekOrigin.Begin);
        var buffer = new byte[length - offset];
        int read = 0;
        while (read < buffer.Length)
        {
            int n = fs.Read(buffer, read, buffer.Length - read);
            if (n == 0) break;
            read += n;
        }

        // Bierzemy tylko pełne linie – ostatnia może być jeszcze w trakcie zapisu przez MTA.
        int lastNewline = Array.LastIndexOf(buffer, (byte)'\n', read - 1);
        if (lastNewline < 0) return;

        string text = Encoding.UTF8.GetString(buffer, 0, lastNewline + 1);
        foreach (var line in text.Split('\n'))
        {
            if (line.Length > 0) onLine(line);
        }
        _offsets[path] = offset + lastNewline + 1;
    }

    private static bool IsLogFile(string name)
    {
        var n = name.ToLowerInvariant();
        return n.EndsWith(".txt") || n.EndsWith(".log") || n.Contains(".log.") || n.StartsWith("console.log");
    }
}
