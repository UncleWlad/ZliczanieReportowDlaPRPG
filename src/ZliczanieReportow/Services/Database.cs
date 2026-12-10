using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Microsoft.Data.Sqlite;

namespace ZliczanieReportow.Services;

/// <summary>Jeden report. Target = nick osoby, na którą był report (null dla starych wpisów).</summary>
public record Report(DateTime Timestamp, bool Accepted, string? Target = null);

/// <summary>Przyjęty report dowolnego członka administracji (z logów). Admin = kto przyjął, Target = na kogo.</summary>
public record TeamReport(DateTime Timestamp, string Admin, string Target);

/// <summary>
/// Ta sama baza co w starej wersji (%APPDATA%\ZliczanieReportow\zliczanie.db),
/// więc cała historia przechodzi automatycznie.
/// </summary>
public static class Database
{
    public static readonly string Folder =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ZliczanieReportow");

    public static readonly string DbPath = Path.Combine(Folder, "zliczanie.db");

    private const string TsFormat = "yyyy-MM-dd HH:mm:ss";
    private static readonly object Lock = new();
    private static bool _initialized;

    private static SqliteConnection Open()
    {
        Directory.CreateDirectory(Folder);
        var conn = new SqliteConnection($"Data Source={DbPath};Default Timeout=10");
        conn.Open();
        if (!_initialized)
        {
            Exec(conn, "PRAGMA journal_mode=WAL;");
            Exec(conn, "CREATE TABLE IF NOT EXISTS settings (key TEXT PRIMARY KEY, value TEXT);");
            Exec(conn, "CREATE TABLE IF NOT EXISTS reports (timestamp TEXT, typ TEXT, UNIQUE(timestamp, typ));");
            // v2.1: nick osoby, na którą był report
            if (!HasColumn(conn, "reports", "target"))
                Exec(conn, "ALTER TABLE reports ADD COLUMN target TEXT;");
            Exec(conn, "CREATE TABLE IF NOT EXISTS team_accepted (timestamp TEXT, admin TEXT, target TEXT, UNIQUE(timestamp, admin, target));");
            _initialized = true;
        }
        return conn;
    }

    private static bool HasColumn(SqliteConnection conn, string table, string column)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"PRAGMA table_info({table});";
        using var rd = cmd.ExecuteReader();
        while (rd.Read())
            if (string.Equals(rd.GetString(1), column, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    private static long Count(SqliteConnection conn, SqliteTransaction tx)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT COUNT(*) FROM reports";
        return (long)(cmd.ExecuteScalar() ?? 0L);
    }

    private static void Exec(SqliteConnection conn, string sql)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    public static string GetSetting(string key, string fallback = "")
    {
        lock (Lock)
        {
            try
            {
                using var conn = Open();
                using var cmd = conn.CreateCommand();
                cmd.CommandText = "SELECT value FROM settings WHERE key = $k";
                cmd.Parameters.AddWithValue("$k", key);
                return cmd.ExecuteScalar() as string ?? fallback;
            }
            catch
            {
                return fallback;
            }
        }
    }

    public static void SetSetting(string key, string value)
    {
        lock (Lock)
        {
            using var conn = Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "INSERT OR REPLACE INTO settings (key, value) VALUES ($k, $v)";
            cmd.Parameters.AddWithValue("$k", key);
            cmd.Parameters.AddWithValue("$v", value);
            cmd.ExecuteNonQuery();
        }
    }

    /// <summary>
    /// Dodaje reporty, pomija duplikaty. Starym wpisom (bez nicku) uzupełnia nick, jeśli jest w logach.
    /// Zwraca liczbę faktycznie dodanych nowych reportów.
    /// </summary>
    public static int AddReports(IReadOnlyCollection<Report> reports)
    {
        if (reports.Count == 0) return 0;
        lock (Lock)
        {
            using var conn = Open();
            using var tx = conn.BeginTransaction();
            long before = Count(conn, tx);
            using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText =
                "INSERT INTO reports (timestamp, typ, target) VALUES ($t, $y, $g) " +
                "ON CONFLICT(timestamp, typ) DO UPDATE SET target = excluded.target " +
                "WHERE reports.target IS NULL AND excluded.target IS NOT NULL";
            var pt = cmd.Parameters.Add("$t", SqliteType.Text);
            var py = cmd.Parameters.Add("$y", SqliteType.Text);
            var pg = cmd.Parameters.Add("$g", SqliteType.Text);
            foreach (var r in reports)
            {
                pt.Value = r.Timestamp.ToString(TsFormat, CultureInfo.InvariantCulture);
                py.Value = r.Accepted ? "przyjal" : "odrzucil";
                pg.Value = (object?)r.Target ?? DBNull.Value;
                cmd.ExecuteNonQuery();
            }
            long after = Count(conn, tx);
            tx.Commit();
            return (int)(after - before);
        }
    }

    /// <summary>Zapisuje przyjęte reporty całej administracji (pomija duplikaty). Zwraca liczbę nowych.</summary>
    public static int AddTeamReports(IReadOnlyCollection<TeamReport> reports)
    {
        if (reports.Count == 0) return 0;
        lock (Lock)
        {
            using var conn = Open();
            using var tx = conn.BeginTransaction();
            using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = "INSERT OR IGNORE INTO team_accepted (timestamp, admin, target) VALUES ($t, $a, $g)";
            var pt = cmd.Parameters.Add("$t", SqliteType.Text);
            var pa = cmd.Parameters.Add("$a", SqliteType.Text);
            var pg = cmd.Parameters.Add("$g", SqliteType.Text);
            int added = 0;
            foreach (var r in reports)
            {
                pt.Value = r.Timestamp.ToString(TsFormat, CultureInfo.InvariantCulture);
                pa.Value = r.Admin;
                pg.Value = r.Target;
                added += cmd.ExecuteNonQuery();
            }
            tx.Commit();
            return added;
        }
    }

    /// <summary>Przyjęte reporty całej administracji od podanej chwili.</summary>
    public static List<TeamReport> LoadTeamReports(DateTime since)
    {
        var list = new List<TeamReport>();
        lock (Lock)
        {
            using var conn = Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT timestamp, admin, target FROM team_accepted WHERE timestamp >= $s";
            cmd.Parameters.AddWithValue("$s", since.ToString(TsFormat, CultureInfo.InvariantCulture));
            using var rd = cmd.ExecuteReader();
            while (rd.Read())
            {
                if (DateTime.TryParseExact(rd.GetString(0), TsFormat, CultureInfo.InvariantCulture,
                        DateTimeStyles.None, out var ts))
                    list.Add(new TeamReport(ts, rd.GetString(1), rd.GetString(2)));
            }
        }
        return list;
    }

    public static List<Report> LoadReports()
    {
        var list = new List<Report>();
        lock (Lock)
        {
            using var conn = Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT timestamp, typ, target FROM reports";
            using var rd = cmd.ExecuteReader();
            while (rd.Read())
            {
                if (DateTime.TryParseExact(rd.GetString(0), TsFormat, CultureInfo.InvariantCulture,
                        DateTimeStyles.None, out var ts))
                {
                    list.Add(new Report(ts, rd.GetString(1) == "przyjal", rd.IsDBNull(2) ? null : rd.GetString(2)));
                }
            }
        }
        return list;
    }
}
