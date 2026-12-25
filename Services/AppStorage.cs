using System.Diagnostics;
using System.IO;
using System.Text.Json;

namespace LolWpfApp;

/// <summary>
/// Zapis ustawień w %AppData%\LeagueHelper. Wcześniej pliki lądowały w bieżącym katalogu,
/// więc uruchomienie z innego skrótu "gubiło" ustawienia. Stare pliki są kopiowane przy pierwszym odczycie.
/// </summary>
public static class AppStorage
{
    public const string RunesFile = "runes_config.json";
    public const string DraftFile = "draft_config.json";
    public const string SettingsFile = "settings.json";
    public const string ChampionsFile = "champions_cache.json";

    public const string BeforeImportFile = "before_import.json";

    private static readonly JsonSerializerOptions Options = new() { PropertyNameCaseInsensitive = true };

    public static string Folder { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "LeagueHelper");

    public static T Load<T>(string fileName) where T : new()
    {
        var path = Path.Combine(Folder, fileName);
        try
        {
            if (!File.Exists(path)) ImportLegacyFile(fileName, path);
            if (!File.Exists(path)) return new T();
            return JsonSerializer.Deserialize<T>(File.ReadAllText(path), Options) ?? new T();
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Load {fileName}: {ex}");
            // Uszkodzony plik zostawiamy jako .bad, żeby kolejny zapis go nie zniszczył
            try { File.Copy(path, path + ".bad", overwrite: true); } catch { }
            return new T();
        }
    }

    /// <summary>Zwraca false, gdy zapis się nie udał.</summary>
    public static bool Save<T>(string fileName, T value) => SaveTo(Path.Combine(Folder, fileName), value);

    public static bool SaveTo<T>(string path, T value)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            // Zapis przez plik tymczasowy: przerwany zapis nie uszkodzi istniejących danych
            var temp = path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(value));
            File.Move(temp, path, overwrite: true);
            return true;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Save {path}: {ex}");
            return false;
        }
    }

    private static void ImportLegacyFile(string fileName, string target)
    {
        var legacy = new[] { AppContext.BaseDirectory, Environment.CurrentDirectory }
            .Select(dir => new FileInfo(Path.Combine(dir, fileName)))
            .Where(f => f.Exists)
            .OrderByDescending(f => f.LastWriteTimeUtc)
            .FirstOrDefault();
        if (legacy == null) return;

        Directory.CreateDirectory(Folder);
        legacy.CopyTo(target);
    }
}
