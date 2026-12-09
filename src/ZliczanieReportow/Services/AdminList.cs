using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace ZliczanieReportow.Services;

/// <summary>
/// Lista członków administracji pobierana z tematu „Skład administracji” na forum ProjectRPG.
/// Reporty przyjęte NA te osoby nie liczą się do normy.
/// Liczone rangi: RCON, Senior Administrator, Administrator, Moderator, Supporter.
/// </summary>
public sealed class AdminList
{
    public const string ForumUrl = "https://projectrpg.pl/topic/123-sk%C5%82ad-administracji/";

    private static readonly HttpClient Http = CreateHttp();

    private HashSet<string> _forum = new(StringComparer.OrdinalIgnoreCase);
    private HashSet<string> _extra = new(StringComparer.OrdinalIgnoreCase);

    public DateTime? UpdatedAt { get; private set; }
    public int ForumCount => _forum.Count;
    public string ExtraText { get; private set; } = "";

    public AdminList()
    {
        // Ostatnia zapamiętana lista – działa też bez internetu
        _forum = ToSet(Database.GetSetting("admin_forum").Split('\n'));
        if (DateTime.TryParse(Database.GetSetting("admin_forum_updated"), CultureInfo.InvariantCulture,
                DateTimeStyles.RoundtripKind, out var dt))
            UpdatedAt = dt;
        SetExtra(Database.GetSetting("admin_extra"), save: false);
    }

    public bool IsAdmin(string? nick)
    {
        if (string.IsNullOrWhiteSpace(nick)) return false;
        nick = nick.Trim();
        return _forum.Contains(nick) || _extra.Contains(nick);
    }

    /// <summary>Nicki dopisane ręcznie (np. gdy nick w grze różni się od forum), oddzielone przecinkami.</summary>
    public void SetExtra(string text, bool save = true)
    {
        _extra = ToSet(text.Split(',', ';', '\n'));
        ExtraText = string.Join(", ", _extra);
        if (save) Database.SetSetting("admin_extra", ExtraText);
    }

    /// <summary>Pobiera aktualną listę z forum. Zwraca liczbę osób.</summary>
    public async Task<int> RefreshAsync()
    {
        string html = await Http.GetStringAsync(ForumUrl);
        var nicks = Parse(html);
        if (nicks.Count < 5)
            throw new InvalidOperationException("Nie udało się odczytać listy z forum (strona mogła się zmienić).");

        _forum = ToSet(nicks);
        UpdatedAt = DateTime.Now;
        Database.SetSetting("admin_forum", string.Join("\n", _forum));
        Database.SetSetting("admin_forum_updated", UpdatedAt.Value.ToString("o", CultureInfo.InvariantCulture));
        return _forum.Count;
    }

    /// <summary>
    /// Wyciąga nicki z pierwszego posta tematu. Każda ranga to nagłówek, pod nim linki do profili.
    /// Zbieramy linki tylko pod nagłówkami wybranych rang.
    /// </summary>
    public static List<string> Parse(string html)
    {
        // Tylko treść pierwszego posta (bez paska bocznego, stopki itd.)
        int start = html.IndexOf("data-role=\"commentContent\"", StringComparison.Ordinal);
        if (start >= 0)
        {
            int end = html.IndexOf("</article>", start, StringComparison.Ordinal);
            html = html.Substring(start, (end > start ? end : html.Length) - start);
        }

        // Linki do profili zamieniamy na znaczniki \u0001nick\u0002
        html = Regex.Replace(html, @"<a\b[^>]*href=""[^""]*/profile/[^""]*""[^>]*>(.*?)</a>",
            m => "\u0001" + Regex.Replace(m.Groups[1].Value, "<[^>]+>", "") + "\u0002",
            RegexOptions.Singleline | RegexOptions.IgnoreCase);
        html = Regex.Replace(html, @"<\s*/?\s*(br|p|li|div|h\d|ul|ol)\b[^>]*>", "\n", RegexOptions.IgnoreCase);
        html = Regex.Replace(html, "<[^>]+>", "");
        html = WebUtility.HtmlDecode(html);

        var result = new List<string>();
        bool include = false;
        foreach (var rawLine in html.Split('\n'))
        {
            string headingPart = Regex.Replace(rawLine, "\u0001.*?\u0002", "").Trim();
            if (headingPart.Length is > 0 and < 50)
            {
                var section = Classify(headingPart);
                if (section.HasValue) include = section.Value;
            }
            if (!include) continue;

            foreach (Match m in Regex.Matches(rawLine, "\u0001(.*?)\u0002"))
            {
                string nick = m.Groups[1].Value.Trim().TrimStart('@').Trim();
                if (nick.Length > 0) result.Add(nick);
            }
        }
        return result;
    }

    /// <summary>true = liczona ranga, false = sekcja do pominięcia, null = to nie jest nagłówek rangi.</summary>
    private static bool? Classify(string heading)
    {
        string h = heading.ToLowerInvariant();
        string[] skip = { "pozostali", "mapper", "programi", "grafi", "modeler" };
        string[] take = { "rcon", "senior", "administrator", "moderator", "support" };
        if (skip.Any(h.Contains)) return false;
        if (take.Any(h.Contains)) return true;
        return null;
    }

    private static HashSet<string> ToSet(IEnumerable<string> items) =>
        new(items.Select(s => s.Trim()).Where(s => s.Length > 0), StringComparer.OrdinalIgnoreCase);

    private static HttpClient CreateHttp()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) ZliczanieReportow");
        http.DefaultRequestHeaders.AcceptLanguage.ParseAdd("pl-PL,pl;q=0.9");
        return http;
    }
}
