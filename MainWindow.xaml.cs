using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;

namespace LolWpfApp;

/// <summary>
/// Okno główne: start, ładowanie danych, listy draftu i skiny.
/// Automatyzacja jest w MainWindow.Automation.cs, a edytor run w MainWindow.Runes.cs.
/// </summary>
public partial class MainWindow : Window
{
    private readonly LcuClient _lcu = new();
    private readonly CancellationTokenSource _closing = new();

    private readonly Dictionary<int, ChampionInfo> _champions = [];
    private Dictionary<int, string> _skinRarity = [];
    private List<ChampionRunes> _presets = [];
    private AppSettings _settings = new();

    private readonly ChampionDrag _drag;
    private ObservableCollection<ChampionInfo>? _addTarget; // lista, dla której "+" otworzył wybór championa

    private readonly List<RoleLists> _roles =
    [
        new() { Key = "TOP", Title = "TOP" },
        new() { Key = "JNG", Title = "JUNGLE" },
        new() { Key = "MID", Title = "MID" },
        new() { Key = "BOT", Title = "BOT" },
        new() { Key = "SUP", Title = "SUPPORT" },
    ];

    public MainWindow()
    {
        InitializeComponent();
        VersionText.Text = "Version " + UpdateChecker.Current;
        RolesView.ItemsSource = _roles;
        DataFolderText.Text = AppStorage.Folder;
        _drag = new ChampionDrag(DragLayer, (DataTemplate)FindResource("DraftGhost"), SaveDraft);
        _drag.AttachSource(SelectedChampion);
        DraftPicker.SelectedChanged += (_, _) => UpdateDraftHint();
        DraftPicker.Picked += DraftPicker_Picked;
        DraftPicker.Closed += (_, _) => { _addTarget = null; UpdateDraftHint(); };
        RunePicker.SelectedChanged += RunePicker_SelectedChanged;

        LoadSavedData();
        BuildRuneSelectors();
        SetConnected(false);

        Loaded += async (_, _) => await MonitorAsync(_closing.Token);
        Closed += (_, _) =>
        {
            _closing.Cancel();
            TrayIcon.Dispose(); // bez tego martwa ikona zostaje w zasobniku
            Application.Current.Shutdown();
        };
    }

    // ===== Zapisane dane =====

    private void LoadSavedData()
    {
        _settings = AppStorage.Load<AppSettings>(AppStorage.SettingsFile);
        ShowSettings();
        _presets = AppStorage.Load<List<ChampionRunes>>(AppStorage.RunesFile);

        // Lista championów z ostatniego uruchomienia pozwala edytować draft bez włączonej gry
        foreach (var (id, name) in AppStorage.Load<Dictionary<int, string>>(AppStorage.ChampionsFile))
            GetChampion(id).Name = name;

        ShowDraft(AppStorage.Load<DraftConfig>(AppStorage.DraftFile));
        RefreshChampions();
    }

    private void ShowSettings()
    {
        // Lokalna kopia, bo zmiana kontrolki od razu zapisuje ustawienia z ekranu
        var (accept, lobby, skinMode) = (_settings.MinimizeAfterAccept, _settings.MinimizeDuringLobby, _settings.SkinMode);
        MinimizeAfterAcceptCheck.IsChecked = accept;
        MinimizeDuringLobbyCheck.IsChecked = lobby;
        SkinModeCombo.SelectedValue = skinMode;
        if (SkinModeCombo.SelectedIndex < 0) SkinModeCombo.SelectedIndex = 0;
    }

    private void ShowDraft(DraftConfig draft)
    {
        foreach (var role in _roles)
        {
            Fill(role.Picks, draft.Picks);
            Fill(role.Bans, draft.Bans);

            void Fill(ObservableCollection<ChampionInfo> list, Dictionary<string, List<int>> saved)
            {
                list.Clear();
                foreach (int id in saved.GetValueOrDefault(role.Key) ?? []) list.Add(GetChampion(id));
            }
        }
    }

    private DraftConfig CurrentDraft() => new()
    {
        Picks = _roles.ToDictionary(r => r.Key, r => r.Picks.Select(c => c.Id).ToList()),
        Bans = _roles.ToDictionary(r => r.Key, r => r.Bans.Select(c => c.Id).ToList()),
    };

    private ChampionInfo GetChampion(int id)
    {
        if (!_champions.TryGetValue(id, out var champion))
            _champions[id] = champion = new ChampionInfo { Id = id, Name = $"Champion {id}" };
        return champion;
    }

    private void RefreshChampions()
    {
        foreach (var champion in _champions.Values)
            champion.HasRunes = _presets.Any(p => p.ChampionId == champion.Id);
        var sorted = _champions.Values.OrderBy(c => c.Name, StringComparer.CurrentCulture).ToList();
        DraftPicker.Champions = sorted;
        RunePicker.Champions = sorted;
    }

    private void SettingChanged(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return; // zdarzenia z inicjalizacji okna
        _settings.MinimizeAfterAccept = MinimizeAfterAcceptCheck.IsChecked == true;
        _settings.MinimizeDuringLobby = MinimizeDuringLobbyCheck.IsChecked == true;
        _settings.SkinMode = SkinModeCombo.SelectedValue as string ?? "Drip";
        AppStorage.Save(AppStorage.SettingsFile, _settings);
    }

    // ===== Pobieranie danych z klienta =====

    /// <summary>
    /// Każda część ładuje się niezależnie i jest ponawiana: tuż po zalogowaniu klient
    /// nie ma jeszcze gotowego ekwipunku i zwraca błędy albo puste listy.
    /// </summary>
    private async Task LoadGameDataAsync()
    {
        long summonerId = _lcu.SummonerId;
        var pending = new List<(string Name, Func<Task<bool>> Load)>
        {
            ("champions", LoadChampionsAsync),
            ("runes", LoadRuneDataAsync),
            ("skins", LoadSkinsAsync),
        };

        for (int attempt = 0; attempt < 10 && pending.Count > 0; attempt++)
        {
            if (attempt > 0) await Task.Delay(3000);
            if (_closing.IsCancellationRequested || !_lcu.IsConnected || _lcu.SummonerId != summonerId) return;

            foreach (var part in pending.ToList())
            {
                try
                {
                    if (await part.Load()) pending.Remove(part);
                }
                catch (Exception ex) { Debug.WriteLine($"Load {part.Name}: {ex}"); }
            }
        }

        // Pusta lista skinów po wszystkich próbach to po prostu konto bez skinów
        if (SkinsList.ItemsSource != null) pending.RemoveAll(p => p.Name == "skins");
        if (pending.Count > 0)
            SetActivity($"Could not load: {string.Join(", ", pending.Select(p => p.Name))}", isError: true);
    }

    private async Task<bool> LoadChampionsAsync()
    {
        using var doc = await _lcu.GetJsonAsync($"/lol-champions/v1/inventories/{_lcu.SummonerId}/champions-minimal");
        if (doc == null) return false;

        var names = new Dictionary<int, string>();
        foreach (var champion in doc.RootElement.EnumerateArray())
        {
            int id = champion.GetProperty("id").GetInt32();
            // Poza zakresem są puste sloty i postacie z trybów specjalnych
            if (id is <= 0 or >= 1000) continue;
            names[id] = champion.GetProperty("name").GetString() ?? "";
            if (champion.TryGetProperty("alias", out var alias)) GetChampion(id).Alias = alias.GetString() ?? "";
        }
        if (names.Count == 0) return false;

        foreach (var (id, name) in names) GetChampion(id).Name = name;
        RefreshChampions();
        AppStorage.Save(AppStorage.ChampionsFile, names);
        _ = LoadChampionIconsAsync();
        return true;
    }

    private async Task LoadChampionIconsAsync()
    {
        foreach (var batch in _champions.Values.Where(c => c.Icon == null).OrderBy(c => c.Name).ToList().Chunk(8))
            await Task.WhenAll(batch.Select(async c =>
                c.Icon = await _lcu.GetImageAsync($"/lol-game-data/assets/v1/champion-icons/{c.Id}.png")));
    }

    private async Task<bool> LoadSkinsAsync()
    {
        using var skins = await GetSkinCatalogAsync();
        using var owned = await _lcu.GetJsonAsync("/lol-inventory/v2/inventory/CHAMPION_SKIN");
        if (skins == null || owned == null) return false;

        var catalog = new Dictionary<int, SkinItem>();
        var rarities = new Dictionary<int, string>();
        foreach (var entry in skins.RootElement.EnumerateObject())
        {
            var skin = entry.Value;
            if (!skin.TryGetProperty("id", out var id) || !skin.TryGetProperty("name", out var name)) continue;

            string rarity = Rarities.Normalize(skin.TryGetProperty("rarity", out var r) ? r.GetString() : null);
            rarities[id.GetInt32()] = rarity;

            bool isBase = skin.TryGetProperty("isBase", out var b) && b.ValueKind == JsonValueKind.True;
            if (!isBase) catalog[id.GetInt32()] = new SkinItem
            {
                Name = name.GetString() ?? "",
                Rarity = rarity,
                SplashPath = Text(skin, "uncenteredSplashPath") is { Length: > 0 } full ? full : Text(skin, "splashPath"),
            };
        }
        _skinRarity = rarities;

        static string Text(JsonElement e, string property) =>
            e.TryGetProperty(property, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString()! : "";

        var list = owned.RootElement.EnumerateArray()
            .Select(item => item.GetProperty("itemId").GetInt32())
            .Distinct()
            .Where(catalog.ContainsKey)
            .Select(id => catalog[id])
            .ToList();

        var view = new ListCollectionView(list) { Filter = SkinFilter };
        SkinsList.ItemsSource = view;
        SortSkins(nameof(SkinItem.RarityRank), ListSortDirection.Descending);
        UpdateSkinsSummary();
        return list.Count > 0; // pusto = ekwipunek mógł się jeszcze nie wczytać
    }

    /// <summary>Katalog skinów z klienta gry, a gdyby go nie było - z CommunityDragon.</summary>
    private async Task<JsonDocument?> GetSkinCatalogAsync()
    {
        if (await _lcu.GetJsonAsync("/lol-game-data/assets/v1/skins.json") is { } local) return local;

        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        return JsonDocument.Parse(await http.GetStringAsync(CommunityDragonAssets + "skins.json"));
    }

    private const string CommunityDragonAssets =
        "https://raw.communitydragon.org/latest/plugins/rcp-be-lol-game-data/global/default/v1/";

    // ===== Skiny =====

    private bool SkinFilter(object item) =>
        item is SkinItem skin && skin.Name.Contains(SkinSearchBox.Text.Trim(), StringComparison.CurrentCultureIgnoreCase);

    private void SkinSearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        (SkinsList.ItemsSource as ICollectionView)?.Refresh();
        UpdateSkinsSummary();
    }

    private void SkinsHeader_Click(object sender, RoutedEventArgs e)
    {
        if (SkinsList.ItemsSource is not ICollectionView view || (sender as FrameworkElement)?.Tag is not string property) return;

        var current = view.SortDescriptions.FirstOrDefault();
        var direction = current.PropertyName == property
            ? (current.Direction == ListSortDirection.Ascending ? ListSortDirection.Descending : ListSortDirection.Ascending)
            // Nazwy domyślnie od A, a rzadkość i cena od najwyższej
            : (property == nameof(SkinItem.Name) ? ListSortDirection.Ascending : ListSortDirection.Descending);
        SortSkins(property, direction);
    }

    private void SortSkins(string property, ListSortDirection direction)
    {
        if (SkinsList.ItemsSource is not ICollectionView view) return;
        using (view.DeferRefresh())
        {
            view.SortDescriptions.Clear();
            view.SortDescriptions.Add(new SortDescription(property, direction));
            if (property != nameof(SkinItem.Name))
                view.SortDescriptions.Add(new SortDescription(nameof(SkinItem.Name), ListSortDirection.Ascending));
        }
    }

    private void UpdateSkinsSummary()
    {
        var visible = SkinsList.Items.OfType<SkinItem>().ToList();
        SkinCountText.Text = visible.Count.ToString("N0");
        SkinValueText.Text = $"{visible.Sum(s => s.RpPrice):N0} RP";
    }

    // ===== Podgląd splasha =====

    private void SkinsList_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (ItemsControl.ContainerFromElement(SkinsList, (DependencyObject)e.OriginalSource) is ListViewItem { Content: SkinItem skin })
            _ = ShowSkinAsync(skin);
    }

    private void SkinsList_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || SkinsList.SelectedItem is not SkinItem skin) return;
        _ = ShowSkinAsync(skin);
        e.Handled = true;
    }

    private async Task ShowSkinAsync(SkinItem skin)
    {
        SkinsList.SelectedItem = skin;
        SkinsList.ScrollIntoView(skin);
        SkinPreviewInfo.DataContext = skin;
        SkinPreviewImage.Source = null;
        SkinPreviewStatus.Text = "Loading…";
        SkinPreview.Visibility = Visibility.Visible;

        var splash = await _lcu.GetImageAsync(skin.SplashPath, cache: false);
        if (SkinPreviewInfo.DataContext != skin) return; // w międzyczasie przełączono na inny
        SkinPreviewImage.Source = splash;
        SkinPreviewStatus.Text = splash == null ? "Splash art is not available." : "";
    }

    private void StepSkin(int step)
    {
        int index = SkinsList.Items.IndexOf(SkinPreviewInfo.DataContext) + step;
        if (index >= 0 && index < SkinsList.Items.Count) _ = ShowSkinAsync((SkinItem)SkinsList.Items[index]);
    }

    private void CloseSkinPreview()
    {
        SkinPreview.Visibility = Visibility.Collapsed;
        SkinPreviewInfo.DataContext = SkinPreviewImage.Source = null;
    }

    private void SkinPreview_Click(object sender, MouseButtonEventArgs e) => CloseSkinPreview();
    private void PreviousSkin_Click(object sender, RoutedEventArgs e) => StepSkin(-1);
    private void NextSkin_Click(object sender, RoutedEventArgs e) => StepSkin(1);

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (_drag.HandleKey(e.Key == Key.System ? e.SystemKey : e.Key)) e.Handled = true;
        else if (SkinPreview.Visibility == Visibility.Visible)
        {
            if (e.Key is Key.Left or Key.Up) StepSkin(-1);
            else if (e.Key is Key.Right or Key.Down) StepSkin(1);
            else if (e.Key is Key.Escape or Key.Enter) CloseSkinPreview();
            e.Handled = e.Key != Key.System; // Alt+F4 ma działać
        }
        base.OnPreviewKeyDown(e);
    }

    protected override void OnPreviewKeyUp(KeyEventArgs e)
    {
        // Puszczenie Alt podczas przeciągania: znów przenoszenie, bez otwierania menu okna
        if (_drag.HandleKey(e.Key == Key.System ? e.SystemKey : e.Key)) e.Handled = true;
        base.OnPreviewKeyUp(e);
    }

    // ===== Listy draftu =====

    private void UpdateDraftHint()
    {
        SelectedChampion.DataContext = DraftPicker.Selected;
        SelectedPanel.Visibility = DraftPicker.Selected != null ? Visibility.Visible : Visibility.Collapsed;
        DraftHint.Text = DraftPicker.Selected != null
            ? "Drag onto a list or press +"
            : "Press + to add a champion. Drag between lists to move, hold Alt to copy.";
    }

    private void ClearSelected_Click(object sender, RoutedEventArgs e) => DraftPicker.Clear();

    private void AddPick_Click(object sender, RoutedEventArgs e)
    {
        var role = (RoleLists)((Button)sender).DataContext;
        AddChampion(role.Picks, $"{role.Title} picks");
    }

    private void AddBan_Click(object sender, RoutedEventArgs e)
    {
        var role = (RoleLists)((Button)sender).DataContext;
        AddChampion(role.Bans, $"{role.Title} bans");
    }

    /// <summary>Dodaje wybranego championa, a gdy nie ma kogo dodać - otwiera listę do wyboru.</summary>
    private void AddChampion(ObservableCollection<ChampionInfo> list, string listName)
    {
        if (DraftPicker.Selected is { } champion)
        {
            AddOrFlash(list, champion);
            return;
        }
        DraftHint.Text = $"Choose a champion for {listName}.";
        _addTarget = list;
        DraftPicker.Open();
    }

    private void DraftPicker_Picked(object? sender, ChampionInfo champion)
    {
        if (_addTarget is not { } list) return;
        _addTarget = null;
        AddOrFlash(list, champion);
        DraftPicker.Clear(); // następny "+" znów zapyta o championa
    }

    private void AddOrFlash(ObservableCollection<ChampionInfo> list, ChampionInfo champion)
    {
        if (list.Contains(champion))
        {
            _drag.Flash(list, champion);
            return;
        }
        list.Add(champion);
        SaveDraft();
    }

    private void DraftList_Loaded(object sender, RoutedEventArgs e)
    {
        // Loaded wraca przy każdym powrocie na zakładkę
        var list = (ListBox)sender;
        list.Loaded -= DraftList_Loaded;
        _drag.AttachList(list);
    }

    private void RemoveChampion_Click(object sender, RoutedEventArgs e)
    {
        var button = (Button)sender;
        DependencyObject? parent = button;
        while (parent is not null and not ListBox) parent = VisualTreeHelper.GetParent(parent);
        ((ObservableCollection<ChampionInfo>)((ListBox)parent!).ItemsSource).Remove((ChampionInfo)button.DataContext);
        SaveDraft();
    }

    private void SaveDraft()
    {
        bool saved = AppStorage.Save(AppStorage.DraftFile, CurrentDraft());
        if (!saved) SetActivity("Could not save draft lists", isError: true);
    }

    // ===== Okno =====

    public void ShowFromTray()
    {
        Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
    }

    private void TrayOpen_Click(object sender, RoutedEventArgs e) => ShowFromTray();
    private void HideToTray_Click(object sender, RoutedEventArgs e) => Hide();
    private void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private bool _updateAvailable;

    private async void Update_Click(object sender, RoutedEventArgs e)
    {
        if (_updateAvailable)
        {
            OpenUrl(UpdateChecker.ReleasePage);
            return;
        }

        UpdateButton.IsHitTestVisible = false;
        UpdateText.Text = "Checking…";
        try
        {
            var newer = await UpdateChecker.FindNewerAsync();
            _updateAvailable = newer != null;
            UpdateText.Text = newer != null ? $"Update available: {newer}" : "You're using the latest version";
            if (newer != null) UpdateButton.ToolTip = UpdateChecker.ReleasePage;
            else UpdateButton.IsEnabled = false; // zostaje sam napis
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Update check: {ex}");
            UpdateText.Text = "Could not check for updates. Try again";
        }
        UpdateButton.IsHitTestVisible = true;
    }

    private void OpenGithub_Click(object sender, RoutedEventArgs e) => OpenUrl("https://github.com/exoriem");
    private static void OpenUrl(string url) => Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
}
