using System.IO;
using System.Text.Json;

namespace LolWpfApp;

/// <summary>Plik eksportu. Część, której nie wyeksportowano, jest pusta (null). Nazwy pól to format zapisu.</summary>
public class BackupData
{
    public Dictionary<string, List<int>>? Picks { get; set; }
    public Dictionary<string, List<int>>? Bans { get; set; }
    public List<ChampionRunes>? Runes { get; set; }
    public AppSettings? Settings { get; set; }

    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsEmpty => Picks == null && Bans == null && Runes == null && Settings == null;

    /// <summary>Czyta eksport, a także same pliki draft_config.json i runes_config.json. Rzuca wyjątek, gdy to nie JSON.</summary>
    public static BackupData Read(string path)
    {
        var json = File.ReadAllText(path);
        var data = json.TrimStart().StartsWith('[')
            ? new BackupData { Runes = JsonSerializer.Deserialize<List<ChampionRunes>>(json) }
            : JsonSerializer.Deserialize<BackupData>(json) ?? new BackupData();

        // Plik mógł być zmieniany ręcznie
        data.Picks = Clean(data.Picks);
        data.Bans = Clean(data.Bans);
        data.Runes = data.Runes?
            .Where(r => r is { ChampionId: > 0, SelectedPerks.Count: 9 })
            .DistinctBy(r => r.ChampionId)
            .ToList();
        return data;
    }

    private static Dictionary<string, List<int>>? Clean(Dictionary<string, List<int>>? lists) =>
        lists?.ToDictionary(l => l.Key, l => (l.Value ?? []).Where(id => id > 0).Distinct().ToList());
}
