using System.Net.Http;
using System.Reflection;
using System.Text.Json;

namespace LolWpfApp;

/// <summary>Porównuje wersję programu z najnowszym wydaniem na GitHubie.</summary>
public static class UpdateChecker
{
    public const string ReleasePage = "https://github.com/Exoriem/League_Helper/releases/latest";
    private const string LatestRelease = "https://api.github.com/repos/Exoriem/League_Helper/releases/latest";

    public static Version Current { get; } = Normalize(Assembly.GetExecutingAssembly().GetName().Version!);

    /// <summary>Tag nowszego wydania albo null, gdy program jest aktualny. Rzuca wyjątek, gdy nie da się sprawdzić.</summary>
    public static async Task<string?> FindNewerAsync()
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("LeagueHelper"); // GitHub odrzuca zapytania bez tego nagłówka
        using var doc = JsonDocument.Parse(await http.GetStringAsync(LatestRelease));
        var tag = doc.RootElement.GetProperty("tag_name").GetString()!;
        return Normalize(Version.Parse(tag.TrimStart('v', 'V'))) > Current ? tag : null;
    }

    /// <summary>"1.1" i "1.1.0" to ta sama wersja, choć klasa Version uważa inaczej.</summary>
    private static Version Normalize(Version v) => new(v.Major, v.Minor, Math.Max(v.Build, 0));
}
