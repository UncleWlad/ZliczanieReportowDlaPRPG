using System.Linq;
using System.Reflection;

namespace ZliczanieReportow.Services;

public static class AppInfo
{
    public const string Name = "Zliczanie Reportów";

    /// <summary>Wersja z pliku .csproj (lub z taga przy wydaniu przez GitHub Actions).</summary>
    public static string Version { get; } =
        (Assembly.GetExecutingAssembly()
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.0.0")
        .Split('+')[0];

    /// <summary>Adres repozytorium z aktualizacjami (ustawiany w .csproj / przez GitHub Actions).</summary>
    public static string GitHubRepo { get; } =
        Assembly.GetExecutingAssembly()
            .GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(a => a.Key == "GitHubRepo")?.Value ?? "";
}
