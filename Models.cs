using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Media;

namespace LolWpfApp;

public abstract class ObservableObject : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected void Set<T>(ref T field, T value, [CallerMemberName] string? property = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(property));
    }
}

/// <summary>Jeden champion. Ta sama instancja jest używana na wszystkich listach.</summary>
public class ChampionInfo : ObservableObject
{
    private string _name = "";
    private ImageSource? _icon;
    private bool _hasRunes;

    public int Id { get; init; }
    public string Alias { get; set; } = ""; // nazwa techniczna, np. "MonkeyKing"; pusta bez klienta gry
    public string Name { get => _name; set => Set(ref _name, value); }
    public ImageSource? Icon { get => _icon; set => Set(ref _icon, value); }
    public bool HasRunes { get => _hasRunes; set => Set(ref _hasRunes, value); }
}

/// <summary>Kolumna roli w zakładce draftu. Kolejność na listach to priorytet.</summary>
public class RoleLists
{
    public required string Key { get; init; }   // klucz w draft_config.json: TOP/JNG/MID/BOT/SUP
    public required string Title { get; init; }
    public ObservableCollection<ChampionInfo> Picks { get; } = [];
    public ObservableCollection<ChampionInfo> Bans { get; } = [];
}

public class SkinItem
{
    public string Name { get; init; } = "";
    public string Rarity { get; init; } = Rarities.Unknown;
    public string SplashPath { get; init; } = "";
    public int RarityRank => Rarities.Rank(Rarity);
    public int RpPrice => Rarities.Price(Rarity);
    public string RpPriceDisplay => RpPrice > 0 ? RpPrice.ToString("N0") : "-";
}

public static class Rarities
{
    public const string Unknown = "Unknown";

    // rarity -> (kolejność sortowania, szacunkowa cena RP)
    private static readonly Dictionary<string, (int Rank, int Rp)> Table = new()
    {
        ["Transcendent"] = (8, 5000),
        ["Exalted"] = (7, 3500),
        ["Ultimate"] = (6, 3250),
        ["Mythic"] = (5, 3250),
        ["Legendary"] = (4, 1820),
        ["Epic"] = (3, 1350),
        ["Rare"] = (2, 950),
        ["Common"] = (1, 450),
        [Unknown] = (0, 0),
    };

    public static int Rank(string rarity) => Table.GetValueOrDefault(rarity).Rank;
    public static int Price(string rarity) => Table.GetValueOrDefault(rarity).Rp;

    /// <summary>"kLegendary" -> "Legendary", "kNoRarity" -> "Common", brak danych -> "Unknown".</summary>
    public static string Normalize(string? raw)
    {
        if (string.IsNullOrEmpty(raw)) return Unknown;
        if (raw.Length > 1 && raw[0] == 'k') raw = raw[1..];
        return raw == "NoRarity" ? "Common" : raw;
    }
}

// ===== Dane run z klienta gry =====
public record PerkInfo(int Id, string Name, string IconPath);
public record RuneStyle(int Id, string Name, List<List<int>> Slots);
public record SpellInfo(int Id, string Name, string IconPath);

// ===== Pliki konfiguracyjne (nazwy pól są częścią formatu zapisu - nie zmieniać) =====
public class ChampionRunes
{
    public const int Flash = 4;
    public const int Ignite = 14;

    public int ChampionId { get; set; }
    public int PrimaryStyleId { get; set; }
    public int SubStyleId { get; set; }
    public List<int> SelectedPerks { get; set; } = [];
    public int SpellD { get; set; } = Flash;
    public int SpellF { get; set; } = Ignite;
}

public class DraftConfig
{
    public Dictionary<string, List<int>> Picks { get; set; } = [];
    public Dictionary<string, List<int>> Bans { get; set; } = [];
}

public class AppSettings
{
    public bool MinimizeAfterAccept { get; set; }
    public bool MinimizeDuringLobby { get; set; }
    public string SkinMode { get; set; } = "Drip";
}
