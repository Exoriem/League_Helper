using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace LolWpfApp;

/// <summary>Edytor run i czarów.</summary>
public partial class MainWindow
{
    // id ścieżki -> (nazwa, plik ikony w kliencie, kolor jak w grze)
    private static readonly (int Id, string Name, string Icon, string Color)[] Paths =
    [
        (8000, "Precision", "7201_precision", "#C8AA6E"),
        (8100, "Domination", "7200_domination", "#D44242"),
        (8200, "Sorcery", "7202_sorcery", "#9FAAFC"),
        (8400, "Resolve", "7204_resolve", "#A1D586"),
        (8300, "Inspiration", "7203_whimsy", "#49AAB9"),
    ];

    private static readonly Dictionary<int, (string Name, string Icon)> Shards = new()
    {
        [5008] = ("Adaptive Force", "adaptiveforceicon"),
        [5005] = ("Attack Speed", "attackspeedicon"),
        [5007] = ("Ability Haste", "cdrscalingicon"),
        [5010] = ("Move Speed", "movementspeedicon"),
        [5001] = ("Health Scaling", "healthplusicon"),
        [5011] = ("Health", "healthscalingicon"),
        [5013] = ("Tenacity and Slow Resist", "tenacityicon"),
    };

    private static readonly int[][] ShardRowIds = [[5008, 5005, 5007], [5008, 5010, 5001], [5011, 5013, 5001]];

    // Flash, Ignite, Smite, Teleport, Heal, Ghost, Barrier, Exhaust, Cleanse
    private static readonly int[] SpellIds = [4, 14, 11, 12, 7, 6, 21, 3, 1];

    private Dictionary<int, PerkInfo> _perks = [];
    private Dictionary<int, RuneStyle> _styles = [];
    private Dictionary<int, SpellInfo> _spells = [];

    private int _primaryStyle, _secondaryStyle;
    // 0-3 główne, 4-5 poboczne, 6-8 statystyki
    private int[] _selectedPerks = new int[9];
    private int _spellD = ChampionRunes.Ignite, _spellF = ChampionRunes.Flash;
    private bool _editingSpellD;

    private Panel[] PrimaryRows => [Row0, Row1, Row2, Row3];
    private Panel[] SecondaryRows => [SecRow1, SecRow2, SecRow3];
    private Panel[] ShardRows => [ShardRow1, ShardRow2, ShardRow3];

    // ===== Budowa =====

    private void BuildRuneSelectors()
    {
        foreach (var path in Paths)
        {
            PrimaryPathSelector.Children.Add(CreateRuneButton(path.Id, path.Name, 38, "PathButton", () => SelectPath(path.Id, isPrimary: true)));
            SecondaryPathSelector.Children.Add(CreateRuneButton(path.Id, path.Name, 38, "PathButton", () => SelectPath(path.Id, isPrimary: false)));
        }
        for (int i = 0; i < ShardRowIds.Length; i++)
        {
            int slot = 6 + i;
            foreach (int id in ShardRowIds[i])
            {
                var button = CreateRuneButton(id, Shards[id].Name, 32, "RuneButton", () => _selectedPerks[slot] = id);
                button.Margin = new Thickness(17, 0, 17, 0);
                ShardRows[i].Children.Add(button);
            }
        }
        RefreshRuneUI();
    }

    private RuneButton CreateRuneButton(int id, string name, double size, string style, Action select)
    {
        var button = new RuneButton
        {
            Id = id,
            Width = size,
            Height = size,
            ToolTip = name,
            Style = (Style)FindResource(style),
        };
        button.Click += (_, _) =>
        {
            select();
            RefreshRuneUI();
            SetRuneStatus("Unsaved changes.", "MutedBrush");
        };
        return button;
    }

    private static async Task LoadIconAsync(RuneButton button, Task<BitmapImage?> load) => button.Icon = await load;

    private async Task<bool> LoadRuneDataAsync()
    {
        using var perks = await _lcu.GetJsonAsync("/lol-perks/v1/perks");
        using var styles = await _lcu.GetJsonAsync("/lol-perks/v1/styles");
        using var spells = await _lcu.GetJsonAsync("/lol-game-data/assets/v1/summoner-spells.json");
        if (perks == null || styles == null || spells == null) return false;

        static string Text(System.Text.Json.JsonElement e, string property) =>
            e.TryGetProperty(property, out var p) ? p.GetString() ?? "" : "";

        _perks = perks.RootElement.EnumerateArray()
            .Select(p => new PerkInfo(p.GetProperty("id").GetInt32(), Text(p, "name"), Text(p, "iconPath")))
            .ToDictionary(p => p.Id);
        _styles = styles.RootElement.EnumerateArray()
            .Select(s => new RuneStyle(s.GetProperty("id").GetInt32(), Text(s, "name"),
                s.GetProperty("slots").EnumerateArray()
                    .Select(slot => slot.GetProperty("perks").EnumerateArray().Select(p => p.GetInt32()).ToList())
                    .ToList()))
            .ToDictionary(s => s.Id);
        // Identyfikatory czarów bywają zapisane jako liczby zmiennoprzecinkowe
        _spells = spells.RootElement.EnumerateArray()
            .Select(s => new SpellInfo((int)s.GetProperty("id").GetDouble(), Text(s, "name"), Text(s, "iconPath")))
            .DistinctBy(s => s.Id)
            .ToDictionary(s => s.Id);
        if (_perks.Count == 0 || _styles.Count == 0) return false;

        LoadStaticRuneIcons();
        UpdateRuneEditorState();
        if (RunePicker.Selected is { } champion && _primaryStyle == 0) LoadPresetIntoEditor(champion);
        else RebuildRuneTrees();
        await RefreshSpellIconsAsync();
        return true;
    }

    private void LoadStaticRuneIcons()
    {
        var icons = Paths.ToDictionary(p => p.Id, p => p.Icon);
        foreach (var button in PrimaryPathSelector.Children.OfType<RuneButton>()
                     .Concat(SecondaryPathSelector.Children.OfType<RuneButton>()))
            _ = LoadIconAsync(button, _lcu.GetImageAsync($"/lol-game-data/assets/v1/perk-images/styles/{icons[button.Id]}.png"));

        foreach (var button in ShardRows.SelectMany(r => r.Children.OfType<RuneButton>()))
            _ = LoadShardIconAsync(button);
    }

    private async Task LoadShardIconAsync(RuneButton button)
    {
        string file = $"perk-images/statmods/statmods{Shards[button.Id].Icon}.png";
        button.Icon = await _lcu.GetImageAsync("/lol-game-data/assets/v1/" + file)
                      ?? new BitmapImage(new Uri(CommunityDragonAssets + file));
    }

    private void RebuildRuneTrees()
    {
        BuildTree(_primaryStyle, isPrimary: true);
        BuildTree(_secondaryStyle, isPrimary: false);
        RefreshRuneUI();
    }

    /// <summary>Przyciski powstają synchronicznie, a ikony dochodzą później - szybkie klikanie nie miesza drzewek.</summary>
    private void BuildTree(int styleId, bool isPrimary)
    {
        var rows = isPrimary ? PrimaryRows : SecondaryRows;
        foreach (var row in rows) row.Children.Clear();
        if (!_styles.TryGetValue(styleId, out var style)) return;

        for (int i = 0; i < rows.Length; i++)
        {
            int slot = isPrimary ? i : i + 1; // poboczne drzewko nie ma run kluczowych
            if (slot >= style.Slots.Count) break;

            // Niektóre rzędy mają 4 runy i muszą zmieścić się w tej samej szerokości
            bool crowded = style.Slots[slot].Count > 3;
            double size = slot > 0 ? 50 : crowded ? 54 : 70;
            foreach (int perkId in style.Slots[slot])
            {
                if (!_perks.TryGetValue(perkId, out var perk)) continue;
                var button = CreateRuneButton(perkId, perk.Name, size, slot == 0 ? "KeystoneButton" : "RuneButton", () =>
                {
                    if (isPrimary) _selectedPerks[slot] = perkId;
                    else SelectSecondaryPerk(style, perkId, slot);
                });
                button.Margin = new Thickness(slot == 0 ? 2 : crowded ? 3 : 9, 0, slot == 0 ? 2 : crowded ? 3 : 9, 0);
                rows[i].Children.Add(button);
                _ = LoadIconAsync(button, _lcu.GetImageAsync(perk.IconPath));
            }
        }
    }

    // ===== Wybór =====

    private void SelectPath(int styleId, bool isPrimary)
    {
        if (isPrimary)
        {
            if (styleId == _primaryStyle) return;
            if (styleId == _secondaryStyle)
            {
                _secondaryStyle = 0;
                Array.Clear(_selectedPerks, 4, 2);
                BuildTree(0, isPrimary: false);
            }
            _primaryStyle = styleId;
            Array.Clear(_selectedPerks, 0, 4);
        }
        else
        {
            if (styleId == _secondaryStyle || styleId == _primaryStyle) return;
            _secondaryStyle = styleId;
            Array.Clear(_selectedPerks, 4, 2);
        }
        BuildTree(styleId, isPrimary);
    }

    /// <summary>Dwie runy poboczne muszą pochodzić z różnych rzędów; trzecia wypiera najstarszą.</summary>
    private void SelectSecondaryPerk(RuneStyle style, int perkId, int slot)
    {
        if (_selectedPerks[4] == perkId || _selectedPerks[5] == perkId) return;
        var row = style.Slots[slot];
        if (row.Contains(_selectedPerks[4])) _selectedPerks[4] = perkId;
        else if (row.Contains(_selectedPerks[5])) _selectedPerks[5] = perkId;
        else (_selectedPerks[4], _selectedPerks[5]) = (_selectedPerks[5], perkId);
    }

    private void RefreshRuneUI()
    {
        foreach (var button in PrimaryPathSelector.Children.OfType<RuneButton>())
            button.IsChecked = button.Id == _primaryStyle;
        foreach (var button in SecondaryPathSelector.Children.OfType<RuneButton>())
        {
            button.IsChecked = button.Id == _secondaryStyle;
            button.Visibility = button.Id == _primaryStyle ? Visibility.Collapsed : Visibility.Visible;
        }
        ShowPath(PrimaryTree, PrimaryPathName, PrimaryEmblem, PrimaryPathSelector, _primaryStyle, "Primary path");
        ShowPath(SecondaryTree, SecondaryPathName, SecondaryEmblem, SecondaryPathSelector, _secondaryStyle, "Secondary path");

        CheckBox[] primaryNodes = [PrimaryNode0, PrimaryNode1, PrimaryNode2, PrimaryNode3];
        for (int i = 0; i < 4; i++) primaryNodes[i].IsChecked = MarkRow(PrimaryRows[i], _selectedPerks[i]);

        // Po wybraniu dwóch run pobocznych szarzeje też trzeci rząd
        bool secondaryDone = _selectedPerks[4] != 0 && _selectedPerks[5] != 0;
        foreach (var row in SecondaryRows) MarkRow(row, _selectedPerks[4], _selectedPerks[5], secondaryDone);
        SecondaryNode0.IsChecked = _selectedPerks[4] != 0 || _selectedPerks[5] != 0;
        SecondaryNode1.IsChecked = secondaryDone;

        CheckBox[] shardNodes = [ShardNode0, ShardNode1, ShardNode2];
        for (int i = 0; i < 3; i++) shardNodes[i].IsChecked = MarkRow(ShardRows[i], _selectedPerks[6 + i]);
    }

    /// <summary>Zaznacza wybraną runę i wyszarza resztę rzędu. Zwraca, czy w rzędzie jest wybór.</summary>
    private static bool MarkRow(Panel row, int selected, int otherSelected = 0, bool dimAll = false)
    {
        var buttons = row.Children.OfType<RuneButton>().ToList();
        foreach (var button in buttons) button.IsChecked = button.Id == selected || button.Id == otherSelected;
        bool any = buttons.Any(b => b.IsChecked == true);
        foreach (var button in buttons) button.IsDimmed = button.IsChecked != true && (any || dimAll);
        return any;
    }

    private static void ShowPath(FrameworkElement tree, TextBlock title, Image emblem, Panel selector, int styleId, string placeholder)
    {
        var path = Paths.FirstOrDefault(p => p.Id == styleId);
        tree.Resources["PathBrush"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString(path.Color ?? "#4A5561"));
        title.Text = path.Name ?? placeholder;
        // Bindowanie, bo ikony dochodzą z klienta z opóźnieniem
        var button = selector.Children.OfType<RuneButton>().FirstOrDefault(b => b.Id == styleId);
        if (button == null) emblem.Source = null;
        else emblem.SetBinding(Image.SourceProperty, new Binding(nameof(RuneButton.Icon)) { Source = button });
    }

    private void UpdateRuneEditorState()
    {
        bool ready = _styles.Count > 0 && RunePicker.Selected != null;
        RuneEditorPanel.IsEnabled = ready;
        SpellPanel.IsEnabled = ready;
        SaveRunesButton.IsEnabled = ready;
        RecommendedButton.IsEnabled = ready;
        if (_styles.Count == 0) SetRuneStatus("Start the League client to load runes.", "MutedBrush");
        else if (RunePicker.Selected == null) SetRuneStatus("Choose a champion to edit runes.", "MutedBrush");
    }

    // ===== Champion =====

    private void RunePicker_SelectedChanged(object? sender, EventArgs e)
    {
        UpdateRuneEditorState();
        UpdateStatsLinks();
        if (RunePicker.Selected is not { } champion) return; // tekst w trakcie pisania - zostaw edytor bez zmian

        LoadPresetIntoEditor(champion);
        _ = LoadChampionArtAsync(champion);
    }

    private void LoadPresetIntoEditor(ChampionInfo champion)
    {
        var preset = _presets.FirstOrDefault(p => p.ChampionId == champion.Id);
        _primaryStyle = preset?.PrimaryStyleId ?? 0;
        _secondaryStyle = preset?.SubStyleId ?? 0;
        _selectedPerks = new int[9];
        preset?.SelectedPerks.Take(9).ToList().CopyTo(_selectedPerks);
        _spellD = preset?.SpellD > 0 ? preset.SpellD : ChampionRunes.Ignite;
        _spellF = preset?.SpellF > 0 ? preset.SpellF : ChampionRunes.Flash;

        RebuildRuneTrees();
        _ = RefreshSpellIconsAsync();
        if (_styles.Count > 0)
            SetRuneStatus(preset != null ? "Saved runes loaded." : "No runes saved for this champion yet.",
                preset != null ? "OnBrush" : "MutedBrush");
    }

    private async Task LoadChampionArtAsync(ChampionInfo champion)
    {
        ChampionNameText.Text = champion.Name;
        ChampionImage.Source = champion.Icon;
        ChampionSplash.Source = null;
        try
        {
            using var doc = await _lcu.GetJsonAsync($"/lol-game-data/assets/v1/champions/{champion.Id}.json");
            if (doc?.RootElement.GetProperty("alias").GetString() is not { } alias) return;

            var splash = await _lcu.GetImageAsync(
                $"/lol-game-data/assets/assets/characters/{alias}/skins/base/images/{alias}_splash_uncentered_0.jpg", cache: false);
            var icon = await _lcu.GetImageAsync($"/lol-game-data/assets/v1/champion-icons/{champion.Id}.png");
            if (RunePicker.Selected != champion) return; // w międzyczasie wybrano kogoś innego
            ChampionSplash.Source = splash;
            ChampionImage.Source = icon;
        }
        catch (Exception ex) { Debug.WriteLine($"Champion art: {ex.Message}"); } // grafika jest tylko ozdobą
    }

    // ===== Czary =====

    private void SelectSpell_Click(object sender, RoutedEventArgs e)
    {
        var target = (Button)sender;
        _editingSpellD = target == SpellDButton;

        SpellSelectorGrid.Children.Clear();
        foreach (int id in SpellIds)
        {
            if (!_spells.TryGetValue(id, out var spell)) continue;
            var button = CreateRuneButton(id, spell.Name, 44, "SpellOption", () => SetSpell(id));
            button.IsChecked = id == (_editingSpellD ? _spellD : _spellF);
            SpellSelectorGrid.Children.Add(button);
            _ = LoadIconAsync(button, _lcu.GetImageAsync(spell.IconPath));
        }
        SpellPopup.PlacementTarget = target;
        SpellPopup.IsOpen = true;
    }

    private void SetSpell(int id)
    {
        SpellPopup.IsOpen = false;
        // Wybranie czaru z drugiego slotu zamienia je miejscami
        if (_editingSpellD)
        {
            if (_spellF == id) _spellF = _spellD;
            _spellD = id;
        }
        else
        {
            if (_spellD == id) _spellD = _spellF;
            _spellF = id;
        }
        _ = RefreshSpellIconsAsync();
    }

    private async Task RefreshSpellIconsAsync()
    {
        int d = _spellD, f = _spellF;
        var iconD = _spells.TryGetValue(d, out var spellD) ? await _lcu.GetImageAsync(spellD.IconPath) : null;
        var iconF = _spells.TryGetValue(f, out var spellF) ? await _lcu.GetImageAsync(spellF.IconPath) : null;
        if (d != _spellD || f != _spellF) return; // nowszy wybór już się odświeża
        (SpellDImage.Source, SpellDButton.ToolTip) = (iconD, spellD?.Name);
        (SpellFImage.Source, SpellFButton.ToolTip) = (iconF, spellF?.Name);
    }

    // ===== Zapis =====

    private void SaveRunes_Click(object sender, RoutedEventArgs e)
    {
        if (RunePicker.Selected is not { } champion) return;

        int missing = _selectedPerks.Count(id => id == 0);
        if (missing > 0 || _primaryStyle == 0 || _secondaryStyle == 0)
        {
            SetRuneStatus($"Pick all 9 runes first ({missing} missing).", "DangerTextBrush");
            return;
        }

        _presets.RemoveAll(p => p.ChampionId == champion.Id);
        _presets.Add(new ChampionRunes
        {
            ChampionId = champion.Id,
            PrimaryStyleId = _primaryStyle,
            SubStyleId = _secondaryStyle,
            SelectedPerks = [.. _selectedPerks],
            SpellD = _spellD,
            SpellF = _spellF,
        });
        champion.HasRunes = true;
        if (_runesDoneFor == champion.Id) _runesDoneFor = 0; // zapis w trakcie champ selecta ma od razu zadziałać

        bool saved = AppStorage.Save(AppStorage.RunesFile, _presets);
        SetRuneStatus(saved ? $"Runes saved for {champion.Name}." : "Could not write the runes file.",
            saved ? "OnBrush" : "DangerTextBrush");
    }

    private void SetRuneStatus(string message, string brush)
    {
        RuneStatusText.Text = message;
        RuneStatusText.Foreground = (Brush)FindResource(brush);
    }
}
