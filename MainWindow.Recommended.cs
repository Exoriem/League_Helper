using System.Diagnostics;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace LolWpfApp;

/// <summary>Runy polecane przez klienta gry i linki do stron ze statystykami.</summary>
public partial class MainWindow
{
    private const int SummonersRift = 11;

    // nazwa pozycji w kliencie -> podpis
    private static readonly (string Key, string Title)[] Positions =
        [("TOP", "Top"), ("JUNGLE", "Jungle"), ("MIDDLE", "Mid"), ("BOTTOM", "Bot"), ("UTILITY", "Support")];

    private static readonly int[] DefaultShards = [5008, 5008, 5001];

    private record RecommendedPage(string Position, int PrimaryStyle, int SecondaryStyle, int[] Perks, int[] Spells);

    private async void Recommended_Click(object sender, RoutedEventArgs e)
    {
        if (RunePicker.Selected is not { } champion) return;

        RecommendedButton.IsEnabled = false;
        SetRuneStatus("Loading recommended runes…", "MutedBrush");
        List<RecommendedPage> pages = [];
        try
        {
            pages = await GetRecommendedPagesAsync(champion.Id, lowerCase: false);
            // API klienta nie jest udokumentowane i w innych miejscach podaje pozycje małymi literami
            if (pages.Count == 0) pages = await GetRecommendedPagesAsync(champion.Id, lowerCase: true);
        }
        catch (Exception ex) { Debug.WriteLine($"Recommended runes: {ex}"); }
        UpdateRuneEditorState();

        if (RunePicker.Selected != champion) return; // w międzyczasie wybrano kogoś innego
        if (pages.Count == 0)
        {
            SetRuneStatus($"The client has no recommended runes for {champion.Name}.", "DangerTextBrush");
            return;
        }
        SetRuneStatus("Choose a role and runes.", "MutedBrush");
        ShowRecommendedPages(pages);
    }

    private async Task<List<RecommendedPage>> GetRecommendedPagesAsync(int championId, bool lowerCase)
    {
        var answers = await Task.WhenAll(Positions.Select(p =>
            _lcu.GetJsonAsync($"/lol-perks/v1/recommended-pages/champion/{championId}/position/{(lowerCase ? p.Key.ToLowerInvariant() : p.Key)}/map/{SummonersRift}")));

        var pages = new List<RecommendedPage>();
        for (int i = 0; i < answers.Length; i++)
        {
            using var doc = answers[i];
            if (doc?.RootElement.ValueKind != JsonValueKind.Array) continue;
            foreach (var item in doc.RootElement.EnumerateArray())
                if (ReadRecommendedPage(item, Positions[i].Key) is { } page) pages.Add(page);
        }
        // Dla nietypowej roli klient może oddać propozycje z roli domyślnej - nie powtarzaj ich
        return pages.DistinctBy(p => (p.Position, string.Join(',', p.Perks))).ToList();
    }

    /// <summary>Układa runy z klienta w kolejności edytora. Null, gdy propozycja jest niepełna.</summary>
    private RecommendedPage? ReadRecommendedPage(JsonElement item, string requestedPosition)
    {
        if (!_styles.TryGetValue(item.GetProperty("primaryPerkStyleId").GetInt32(), out var primary) ||
            !_styles.TryGetValue(item.GetProperty("secondaryPerkStyleId").GetInt32(), out var secondary)) return null;

        var ids = item.GetProperty("perks").EnumerateArray().Select(p => p.GetProperty("id").GetInt32()).ToList();
        if (item.TryGetProperty("keystone", out var keystone) && keystone.ValueKind == JsonValueKind.Object)
            ids.Insert(0, keystone.GetProperty("id").GetInt32());

        var perks = new int[9];
        for (int slot = 0; slot < 4 && slot < primary.Slots.Count; slot++)
            perks[slot] = ids.FirstOrDefault(primary.Slots[slot].Contains);
        var minor = secondary.Slots.Skip(1).Take(3).Select(row => ids.FirstOrDefault(row.Contains)).Where(id => id != 0).ToList();
        if (minor.Count != 2 || perks.Take(4).Contains(0)) return null;
        minor.CopyTo(perks, 4);

        var shards = ids.Where(Shards.ContainsKey).ToList();
        for (int row = 0; row < 3; row++)
            perks[6 + row] = shards.Count == 3 && ShardRowIds[row].Contains(shards[row]) ? shards[row] : DefaultShards[row];

        var spells = item.TryGetProperty("summonerSpellIds", out var s) && s.ValueKind == JsonValueKind.Array
            ? s.EnumerateArray().Select(x => (int)x.GetDouble()).Where(SpellIds.Contains).Distinct().ToArray()
            : [];

        var position = item.TryGetProperty("position", out var p) ? p.GetString()?.ToUpperInvariant() : null;
        if (!Positions.Any(known => known.Key == position)) position = requestedPosition;
        return new RecommendedPage(position!, primary.Id, secondary.Id, perks, spells);
    }

    private void ShowRecommendedPages(List<RecommendedPage> pages)
    {
        RecommendedList.Children.Clear();
        foreach (var (key, title) in Positions)
        {
            var forRole = pages.Where(p => p.Position == key).ToList();
            if (forRole.Count == 0) continue;

            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 3, 0, 3) };
            row.Children.Add(new TextBlock
            {
                Text = title,
                Width = 64,
                FontWeight = FontWeights.SemiBold,
                Foreground = (Brush)FindResource("GoldBrush"),
                VerticalAlignment = VerticalAlignment.Center,
            });
            foreach (var page in forRole) row.Children.Add(CreatePageButton(page));
            RecommendedList.Children.Add(row);
        }
        RecommendedPopup.IsOpen = true;
    }

    /// <summary>Przycisk z runą kluczową i poboczną ścieżką.</summary>
    private Button CreatePageButton(RecommendedPage page)
    {
        var keystone = _perks.GetValueOrDefault(page.Perks[0]);
        var path = Paths.FirstOrDefault(p => p.Id == page.SecondaryStyle);
        var keystoneIcon = new Image { Width = 38, Height = 38 };
        var pathIcon = new Image { Width = 20, Height = 20, Margin = new Thickness(4, 0, 0, 0) };
        _ = Load(keystoneIcon, keystone?.IconPath ?? "");
        _ = Load(pathIcon, $"/lol-game-data/assets/v1/perk-images/styles/{path.Icon}.png");

        var button = new Button
        {
            Style = (Style)FindResource("ButtonBase"),
            Height = 46,
            Padding = new Thickness(8, 0, 8, 0),
            Margin = new Thickness(6, 0, 0, 0),
            ToolTip = $"{keystone?.Name} + {path.Name}",
            Content = new StackPanel { Orientation = Orientation.Horizontal, Children = { keystoneIcon, pathIcon } },
        };
        button.Click += (_, _) => ApplyRecommendedPage(page);
        return button;

        async Task Load(Image image, string iconPath) => image.Source = await _lcu.GetImageAsync(iconPath);
    }

    private void ApplyRecommendedPage(RecommendedPage page)
    {
        RecommendedPopup.IsOpen = false;
        (_primaryStyle, _secondaryStyle) = (page.PrimaryStyle, page.SecondaryStyle);
        _selectedPerks = [.. page.Perks];
        if (page.Spells is [var d, var f])
            // Czar, który gracz już ma, zostaje na swoim klawiszu (np. Flash na F)
            (_spellD, _spellF) = d == _spellF || f == _spellD ? (f, d) : (d, f);

        RebuildRuneTrees();
        _ = RefreshSpellIconsAsync();
        SetRuneStatus("Recommended runes set. Press Save runes to keep them.", "GoldBrush");
    }

    // ===== Strony ze statystykami =====

    private static string ShyvUrl(ChampionInfo champion) => $"https://shyv.net/stats/champion/{Slug(champion).ToLowerInvariant()}";
    private static string OnetricksUrl(ChampionInfo champion) => $"https://www.onetricks.gg/pl/champions/builds/{Slug(champion)}";

    /// <summary>Nazwa championa do adresu: "Kha'Zix" -> "Khazix", "Wukong" -> "MonkeyKing".</summary>
    private static string Slug(ChampionInfo champion) =>
        champion.Id == 9 ? "Fiddlesticks" // klient pisze "FiddleSticks", a strony biorą nazwy z publicznych danych Riotu
        : champion.Alias.Length > 0 ? champion.Alias
        : string.Concat(champion.Name.Where(char.IsLetter));

    private void UpdateStatsLinks()
    {
        StatsLinks.Visibility = RunePicker.Selected != null ? Visibility.Visible : Visibility.Collapsed;
        if (RunePicker.Selected is not { } champion) return;
        ShyvLink.ToolTip = ShyvUrl(champion);
        OnetricksLink.ToolTip = OnetricksUrl(champion);
    }

    private void Shyv_Click(object sender, RoutedEventArgs e)
    {
        if (RunePicker.Selected is { } champion) OpenUrl(ShyvUrl(champion));
    }

    private void Onetricks_Click(object sender, RoutedEventArgs e)
    {
        if (RunePicker.Selected is { } champion) OpenUrl(OnetricksUrl(champion));
    }
}
