using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Microsoft.Data.Sqlite;

namespace ZliczanieReportow.Services;

public record Report(DateTime Timestamp, bool Accepted);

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
            _initialized = true;
        }
        return conn;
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

    /// <summary>Dodaje reporty, pomija duplikaty. Zwraca liczbę faktycznie dodanych.</summary>
    public static int AddReports(IReadOnlyCollection<Report> reports)
    {
        if (reports.Count == 0) return 0;
        lock (Lock)
        {
            using var conn = Open();
            using var tx = conn.BeginTransaction();
            using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = "INSERT OR IGNORE INTO reports (timestamp, typ) VALUES ($t, $y)";
            var pt = cmd.Parameters.Add("$t", SqliteType.Text);
            var py = cmd.Parameters.Add("$y", SqliteType.Text);
            int added = 0;
            foreach (var r in reports)
            {
                pt.Value = r.Timestamp.ToString(TsFormat, CultureInfo.InvariantCulture);
                py.Value = r.Accepted ? "przyjal" : "odrzucil";
                added += cmd.ExecuteNonQuery();
            }
            tx.Commit();
            return added;
        }
    }

    public static List<Report> LoadReports()
    {
        var list = new List<Report>();
        lock (Lock)
        {
            using var conn = Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT timestamp, typ FROM reports";
            using var rd = cmd.ExecuteReader();
            while (rd.Read())
            {
                if (DateTime.TryParseExact(rd.GetString(0), TsFormat, CultureInfo.InvariantCulture,
                        DateTimeStyles.None, out var ts))
                {
                    list.Add(new Report(ts, rd.GetString(1) == "przyjal"));
                }
            }
        }
        return list;
    }
}
