using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace LolWpfApp
{

    public class SkinItem
    {

        public string Name { get; set; }
        public string Rarity { get; set; }
        public string RpPriceDisplay { get; set; } // do wyświetlania
        public int RpPrice { get; set; }           // do sortowania
    }
    public class ChampionRunes
    {
        public int ChampionId { get; set; }
        public int PrimaryStyleId { get; set; }
        public int SubStyleId { get; set; }
        public List<int> SelectedPerks { get; set; }
        public int SpellD { get; set; } = 4; // Domyślnie Flash (ID: 4)
        public int SpellF { get; set; } = 14; // Domyślnie Ignite (ID: 14)
    }
    public class LcuRunePage
    {
        public string name { get; set; }
        public int primaryStyleId { get; set; }
        public int subStyleId { get; set; }
        public List<int> selectedPerkIds { get; set; }
        public bool current { get; set; }
    }
    public class DraftConfig
    {
        public Dictionary<string, List<int>> Picks { get; set; } = new Dictionary<string, List<int>>();
        public Dictionary<string, List<int>> Bans { get; set; } = new Dictionary<string, List<int>>();
    }
    public partial class MainWindow : Window
    {
        public class DataDragonResponse { public Dictionary<string, ChampionData> data { get; set; } }


        long summonerId;
        public class ChampionData
        {
            public string id { get; set; }     // To jest nazwa techniczna, np. "Gangplank"
            public string key { get; set; }    // To jest numeryczne ID (jako string!), np. "41"
            public string name { get; set; }   // To jest nazwa wyświetlana
        }

        public class ChampionInfo
        {
            public int id { get; set; }
            public string name { get; set; }          // Nazwa wyświetlana (np. "Wukong")
            public string technicalName { get; set; } // Nazwa do obrazków (np. "MonkeyKing")
        }
        private bool nameSortAscending = true;
        private bool raritySortAscending = false;

        private string port;
        private string token;
        private HttpClient lcuClient;

        private List<ChampionRunes> savedPresets = new List<ChampionRunes>();
        private string configPath = "runes_config.json";
        private Dictionary<int, int> runeRowsMapping = new Dictionary<int, int>();
        private int currentPrimaryStyleId = 0;
        private int currentSecondaryStyleId = 0;
        private List<int> currentSelectedPerks = Enumerable.Repeat(0, 9).ToList();
        private bool priceSortAscending = false; // Domyślnie false, żeby najpierw szły najdroższe

        // hierarchia rarity do sortowania
        private readonly Dictionary<string, int> rarityRank = new Dictionary<string, int>
        {
            { "Transcendent", 8 },
            { "Exalted", 7 },
            { "Ultimate", 6 },
            { "Mythic", 5 },
            { "Legendary", 4 },
            { "Epic", 3 },
            { "Rare", 2 },
            { "Common", 1 },
            { "Unknown", 0 }
        };

        // RP według rarity
        private readonly Dictionary<string, int> rarityRp = new Dictionary<string, int>
        {
            { "Transcendent", 5000 },
            { "Exalted", 3500 },
            { "Ultimate", 3250 },
            { "Mythic", 3250 },
            { "Legendary", 1820 },
            { "Epic", 1350 },
            { "Rare", 950 },
            { "Common", 450 },
            { "Unknown", 0 }
        };
        private string activeSpellSlot = ""; // "D" lub "F"

        private int selectedSpellD = 4;
        private int selectedSpellF = 14;

        private async void SelectSpell_Click(object sender, RoutedEventArgs e)
        {
            var btn = sender as Button;
            activeSpellSlot = btn.Tag.ToString(); // Pobieramy D lub F z Tagu

            // Czyścimy i wypełniamy Popup ikonkami
            SpellSelectorGrid.Children.Clear();

            // Lista najpopularniejszych czarów: Flash, Ignite, Smite, Teleport, Heal, Ghost, Barrier, Exhaust, Cleanse
            int[] spellIds = { 4, 14, 11, 12, 7, 6, 21, 3, 1 };

            foreach (int sId in spellIds)
            {
                var spellBtn = new Button
                {
                    Width = 45,
                    Height = 45,
                    Margin = new Thickness(2),
                    Tag = sId,
                    Style = (Style)FindResource("SpellSelectButtonStyle")
                };
                // SZUKAMY ŚCIEŻKI PO ID
                var spellInfo = allSpells?.FirstOrDefault(x => x.id == sId);
                if (spellInfo != null)
                {
                    // iconPath z LCU już ma w sobie "/lol-game-data/assets/..."
                    spellBtn.Content = new Image { Source = await GetLcuImage(spellInfo.iconPath) };
                }

                spellBtn.Click += (s, ev) =>
                {
                    int selectedId = (int)((Button)s).Tag;
                    SetSpell(selectedId);
                    SpellPopup.IsOpen = false;
                };
                SpellSelectorGrid.Children.Add(spellBtn);
            }
            SpellPopup.PlacementTarget = btn;
            SpellPopup.IsOpen = true;
        }
        private void OpenGithub_Click(object sender, RoutedEventArgs e)
        {
            Process.Start(new ProcessStartInfo("https://github.com/exoriem") { UseShellExecute = true });
        }

        private void OpenCoffee_Click(object sender, RoutedEventArgs e)
        {
            Process.Start(new ProcessStartInfo("https://buycoffee.to/exoriem") { UseShellExecute = true });
        }
        private void RefreshAllPickListsColors()
        {
            ListBox[] allRoleLists = { TOP_Picks, JNG_Picks, MID_Picks, BOT_Picks, SUP_Picks };

            foreach (var listBox in allRoleLists)
            {
                if (listBox == null) continue;

                foreach (var item in listBox.Items)
                {
                    // Pobieramy kontener wizualny (pasek na liście)
                    var lbi = (ListBoxItem)listBox.ItemContainerGenerator.ContainerFromItem(item);
                    if (lbi == null) continue;

                    dynamic champ = item;
                    int champId = champ.id;

                    // Sprawdzamy czy są zapisane runy w Twojej głównej liście savedPresets
                    bool hasRunes = savedPresets.Any(p => p.ChampionId == champId);

                    if (!hasRunes)
                    {
                        // BRAK RUN: Czerwone tło + pasek z boku
                        lbi.Background = new SolidColorBrush(Color.FromArgb(60, 255, 0, 0)); // #3CFF0000
                        lbi.BorderBrush = Brushes.Red;
                        lbi.BorderThickness = new Thickness(0, 0, 3, 0); // Pasek po prawej
                    }
                    else
                    {
                        // SĄ RUNY: Czyścimy tło
                        lbi.Background = Brushes.Transparent;
                        lbi.BorderBrush = Brushes.Transparent;
                        lbi.BorderThickness = new Thickness(0);
                    }
                }
            }
        }

        private async void SetSpell(int spellId)
        {
            // 1. Logika zamiany miejscami (Swap)
            if (activeSpellSlot == "D")
            {
                if (selectedSpellF == spellId) // Jeśli wybrany czar jest już na F
                {
                    selectedSpellF = selectedSpellD; // Przenieś stary D na F
                }
                selectedSpellD = spellId;
            }
            else // activeSpellSlot == "F"
            {
                if (selectedSpellD == spellId) // Jeśli wybrany czar jest już na D
                {
                    selectedSpellD = selectedSpellF; // Przenieś stary F na D
                }
                selectedSpellF = spellId;
            }

            // 2. Odśwież obie ikonki w UI
            await RefreshSpellIcons();
        }

        private async Task RefreshSpellIcons()
        {
            if (allSpells == null) return;

            var spellDInfo = allSpells.FirstOrDefault(x => (int)x.id == selectedSpellD);
            var spellFInfo = allSpells.FirstOrDefault(x => (int)x.id == selectedSpellF);

            if (spellDInfo != null)
                SpellDImage.Source = await GetLcuImage(spellDInfo.iconPath);
            if (spellFInfo != null)
                SpellFImage.Source = await GetLcuImage(spellFInfo.iconPath);
        }
        private void SkinSearchBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            string searchText = SkinSearchBox.Text.ToLower();

            // Pobieramy widok kolekcji podpięty pod ListView
            var view = System.Windows.Data.CollectionViewSource.GetDefaultView(SkinsList.ItemsSource);

            if (view != null)
            {
                if (string.IsNullOrWhiteSpace(searchText))
                {
                    view.Filter = null; // Jeśli puste, pokaż wszystko
                }
                else
                {
                    view.Filter = (obj) =>
                    {
                        var skin = obj as SkinItem;
                        if (skin == null) return false;

                        // Sprawdzamy czy nazwa zawiera wpisany tekst (Prestige, prestige, PRESTIGE - bez znaczenia)
                        return skin.Name.ToLower().Contains(searchText);
                    };
                }

                // Aktualizacja licznika i sumy RP po przefiltrowaniu
                UpdateSkinsSummary(view.Cast<SkinItem>());
            }
        }

        // Pomocnicza metoda do aktualizacji tekstu na dole (żeby suma RP też się zmieniała przy szukaniu)
        private void UpdateSkinsSummary(IEnumerable<SkinItem> filteredList)
        {
            int count = filteredList.Count();
            int totalRp = filteredList.Sum(x => x.RpPrice);
            SkinsSummaryText.Text = $"Łączna wartość (widoczne): {totalRp} RP | Znaleziono: {count}";
        }

        private List<LcuSpellData> allSpells;
        public MainWindow()
        {
            InitializeComponent();
            Loaded += MainWindow_Loaded;
        }

        private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
        {

            try
            {
                if (File.Exists(configPath))
                {
                    var json1 = File.ReadAllText(configPath);
                    // Używamy CaseInsensitive, bo JSON różnie reaguje na wielkość liter
                    var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
                    savedPresets = JsonSerializer.Deserialize<List<ChampionRunes>>(json1, options) ?? new List<ChampionRunes>();

                }
                // ===== LOCKFILE =====
                var lockfile = @"C:\Riot Games\League of Legends\lockfile";
                string content;
                using (var fs = new FileStream(lockfile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (var sr = new StreamReader(fs))
                {
                    content = sr.ReadToEnd();
                }
                var parts = content.Split(':');
                this.port = parts[2];
                this.token = parts[3];

                // ===== LCU CLIENT =====
                var handler = new HttpClientHandler();
                handler.ServerCertificateCustomValidationCallback = HttpClientHandler.DangerousAcceptAnyServerCertificateValidator;
                this.lcuClient = new HttpClient(handler);
                var auth = Convert.ToBase64String(Encoding.ASCII.GetBytes($"riot:{token}"));
                lcuClient.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Basic", auth);

                // ===== SUMMONER =====
                var response = await lcuClient.GetStringAsync($"https://127.0.0.1:{port}/lol-summoner/v1/current-summoner");
                using var json = JsonDocument.Parse(response);
                var gameName = json.RootElement.GetProperty("gameName").GetString();
                var tagLine = json.RootElement.GetProperty("tagLine").GetString();

                Output.Text = $"Nick: {gameName}#{tagLine}";
                try
                {
                    var spellsJson = await lcuClient.GetStringAsync($"https://127.0.0.1:{port}/lol-game-data/assets/v1/summoner-spells.json");
                    allSpells = JsonSerializer.Deserialize<List<LcuSpellData>>(spellsJson);
                }
                catch (Exception ex) { System.Diagnostics.Debug.WriteLine("Summonerspells error"); }
                // ===== CDRAGON CLIENT =====
                var httpClient = new HttpClient();
                var skinsData = await httpClient.GetStringAsync("https://raw.communitydragon.org/latest/plugins/rcp-be-lol-game-data/global/default/v1/skins.json");
                var skinsDb = JsonDocument.Parse(skinsData).RootElement;

                // mapa itemId -> SkinItem
                var skinInfoMap = new Dictionary<int, SkinItem>();

                foreach (var skin in skinsDb.EnumerateObject())
                {
                    var s = skin.Value;

                    if (!s.TryGetProperty("id", out var idProp) ||
                        !s.TryGetProperty("name", out var nameProp))
                        continue;

                    int id = idProp.GetInt32();
                    string name = nameProp.GetString();

                    // poprawa rarity
                    string rarityDisplay = "Unknown";
                    if (s.TryGetProperty("rarity", out var r))
                    {
                        var raw = r.GetString();
                        if (!string.IsNullOrEmpty(raw) && raw.Length > 1 && raw[0] == 'k')
                            raw = raw.Substring(1);
                        rarityDisplay = raw == "NoRarity" ? "Common" : raw;
                    }

                    // przypisanie RP wg rarity
                    int rpPrice = rarityRp.GetValueOrDefault(rarityDisplay, 0);

                    skinInfoMap[id] = new SkinItem
                    {
                        Name = name,
                        Rarity = rarityDisplay,
                        RpPrice = rpPrice,
                        RpPriceDisplay = rpPrice > 0 ? rpPrice.ToString() : "-"
                    };
                }

                // ===== TWOJE SKINY =====
                var ownedSkinsResponse = await lcuClient.GetStringAsync($"https://127.0.0.1:{port}/lol-inventory/v2/inventory/CHAMPION_SKIN");

                var ownedSkins = JsonDocument.Parse(ownedSkinsResponse).RootElement;

                var skinList = new List<SkinItem>();

                foreach (var s in ownedSkins.EnumerateArray())
                {
                    var itemId = s.GetProperty("itemId").GetInt32();

                    if (skinInfoMap.TryGetValue(itemId, out var skinItem))
                        skinList.Add(skinItem);
                }

                // sortowanie domyślnie po nazwie
                // suma RP wszystkich skinów
                skinList = skinList
                    .OrderByDescending(x => rarityRank.GetValueOrDefault(x.Rarity, 0))
                    .ThenBy(x => x.Name) // Alfabetycznie wewnątrz tej samej rzadkości
                    .ToList();
                SkinsList.ItemsSource = skinList;
                int totalRp = skinList.Sum(x => x.RpPrice);
                SkinsSummaryText.Text = $"Skins value: {totalRp} RP | Owned skins: {skinList.Count}";

                // --- POBIERANIE WSZYSTKICH CHAMPIONÓW Z KLIENTA (LCU) ---
                if (lcuClient != null)
                {
                    try
                    {
                        // 1. Najpierw pobieramy dane o aktualnym graczu, aby mieć summonerId
                        var summonerRes = await lcuClient.GetStringAsync($"https://127.0.0.1:{port}/lol-summoner/v1/current-summoner");
                        using var summonerJson = JsonDocument.Parse(summonerRes);
                        summonerId = summonerJson.RootElement.GetProperty("summonerId").GetInt64();

                        // 2. Pobieramy pełną listę championów z inwentarza (wszystkie postacie w grze)
                        var allChampsRes = await lcuClient.GetStringAsync($"https://127.0.0.1:{port}/lol-champions/v1/inventories/{summonerId}/champions-minimal");

                        using var doc = JsonDocument.Parse(allChampsRes);
                        var allChampsList = new List<ChampionInfo>();

                        foreach (var champ in doc.RootElement.EnumerateArray())
                        {
                            int id = champ.GetProperty("id").GetInt32();
                            string name = champ.GetProperty("name").GetString();

                            // ID 0 lub ujemne to zazwyczaj błędy/puste sloty
                            if (id > 0 && id < 1000)
                            {
                                allChampsList.Add(new ChampionInfo { id = id, name = name });
                            }
                        }

                        var sortedChamps = allChampsList.OrderBy(c => c.name).ToList();

                        // 3. Przypisujemy do ComboBoxów
                        AllChampsCombo.ItemsSource = sortedChamps;
                        RuneChampCombo.ItemsSource = sortedChamps;
                        this.sortedAll = sortedChamps;
                        LoadDraftSettings();
                    }
                    catch (Exception ex)
                    {
                        Output.Text = "ERROR DOWNLOADING CHAMPIONS FROM LCU" ;
                    }
                }

            }
            catch (Exception ex)
            {
                Output.Text = "LOL CLIENT NOT FOUND.";
            }
            LoadPathIcons();
            LoadShardsUI();
            Dispatcher.BeginInvoke(new Action(() => RefreshAllPickListsColors()), System.Windows.Threading.DispatcherPriority.Background);

            // koniec MainWindow_Loaded
        }
        private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton == MouseButton.Left)
                this.DragMove(); // Pozwala przeciągać okno myszką
        }

        private void SkinsListColumnHeader_Click(object sender, RoutedEventArgs e)
        {
            // 1. Sprawdzamy czy kliknięto w nagłówek z Tagiem
            if (e.OriginalSource is GridViewColumnHeader header && header.Tag != null)
            {
                string tag = header.Tag.ToString();

                // 2. Pobieramy aktualną listę z ListView
                var list = SkinsList.ItemsSource as List<SkinItem>;
                if (list == null) return;

                // 3. Logika sortowania
                switch (tag)
                {
                    case "Name":
                        list = nameSortAscending
                            ? list.OrderBy(x => x.Name).ToList()
                            : list.OrderByDescending(x => x.Name).ToList();
                        nameSortAscending = !nameSortAscending;
                        break;

                    case "Rarity":
                        list = raritySortAscending
                            ? list.OrderBy(x => rarityRank.GetValueOrDefault(x.Rarity, 0)).ToList()
                            : list.OrderByDescending(x => rarityRank.GetValueOrDefault(x.Rarity, 0)).ToList();
                        raritySortAscending = !raritySortAscending;
                        break;

                    case "Price":
                        if (priceSortAscending)
                        {
                            // Od najtańszych do najdroższych
                            list = list.OrderBy(x => x.RpPrice).ToList();
                        }
                        else
                        {
                            // Od najdroższych do najtańszych (rekomendowane)
                            list = list.OrderByDescending(x => x.RpPrice).ToList();
                        }
                        priceSortAscending = !priceSortAscending; // Zmiana kierunku na następne kliknięcie
                        break;
                }

                // 4. Przypisanie posortowanej listy z powrotem do UI
                SkinsList.ItemsSource = list;
            }
        }

        private void AddPickRole_Click(object sender, RoutedEventArgs e)
        {
            var champ = AllChampsCombo.SelectedItem as ChampionInfo;
            string role = (sender as Button).Tag.ToString();
            if (champ == null) return;

            ListBox target = (ListBox)this.FindName(role + "_Picks");
            if (!target.Items.Cast<ChampionInfo>().Any(x => x.id == champ.id))
            {
                target.Items.Add(champ);
                SaveDraftSettings();
            }
            Dispatcher.BeginInvoke(new Action(() => RefreshAllPickListsColors()), System.Windows.Threading.DispatcherPriority.Background);

        }

        private void AddBanRole_Click(object sender, RoutedEventArgs e)
        {
            var btn = sender as Button;
            if (btn == null || AllChampsCombo.SelectedItem == null) return;

            string rolePrefix = btn.Tag.ToString(); // np. "TOP"
            var champ = AllChampsCombo.SelectedItem as ChampionInfo;

            // Szukamy ListBoxa o nazwie np. TOP_Bans
            ListBox targetList = (ListBox)this.FindName(rolePrefix + "_Bans");

            if (targetList != null)
            {
                // Sprawdzamy czy champ już tam jest
                bool exists = targetList.Items.Cast<ChampionInfo>().Any(x => x.id == champ.id);
                if (!exists)
                {
                    targetList.Items.Add(champ);
                    SaveDraftSettings();
                }
            }
        }
        private void RemoveFromRole_Click(object sender, RoutedEventArgs e)
        {
            var btn = sender as Button;
            if (btn == null) return;

            ListBox targetList = (ListBox)this.FindName(btn.Tag.ToString());
            if (targetList != null && targetList.SelectedItem != null)
            {
                targetList.Items.Remove(targetList.SelectedItem);
                SaveDraftSettings();
            }
        }
            static readonly IntPtr HWND_BOTTOM = new IntPtr(1);
        private async void AutoAcceptToggleButton_Click(object sender, RoutedEventArgs e)
        {


            var btn = sender as System.Windows.Controls.Primitives.ToggleButton;
            if (btn?.IsChecked != true) return;

            await Task.Run(async () =>
            {
                while (true)
                {
                    bool stillOn = false;
                    Dispatcher.Invoke(() => stillOn = btn.IsChecked ?? false);
                    if (!stillOn) break;

                    if (lcuClient != null)
                    {
                        try
                        {
                            // Sprawdzamy czy jest aktywne zaproszenie do gry (Ready Check)
                            var res = await lcuClient.GetAsync($"https://127.0.0.1:{port}/lol-matchmaking/v1/ready-check");
                            if (res.IsSuccessStatusCode)
                            {
                                var content = await res.Content.ReadAsStringAsync();
                                using var doc = JsonDocument.Parse(content);
                                var root = doc.RootElement;

                                string state = root.GetProperty("state").GetString();
                                string playerResponse = root.GetProperty("playerResponse").GetString();

                                if (state == "InProgress" && playerResponse == "None")
                                {
                                    var acceptRes = await lcuClient.PostAsync($"https://127.0.0.1:{port}/lol-matchmaking/v1/ready-check/accept", null);

                                    if (acceptRes.IsSuccessStatusCode)
                                    {
                                        Dispatcher.Invoke(() => Output.Text = "Mecz zaakceptowany!");

                                        bool isStealth = false;
                                        Dispatcher.Invoke(() => isStealth = StealthModeCheck.IsChecked ?? false);

                                        if (isStealth == true)
                                        {
                                            [System.Runtime.InteropServices.DllImport("user32.dll")]
                                            static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

                                            // Stałe dla ShowWindow
                                            const int SW_MINIMIZE = 6;
                                            var processes = System.Diagnostics.Process.GetProcessesByName("LeagueClientUx");
                                            foreach (var p in processes)
                                            {
                                                // WYMUSZONE MINIMALIZOWANIE OKNA W WINDOWSIE
                                                ShowWindow(p.MainWindowHandle, SW_MINIMIZE);
                                            }
                                        }
                                    }
                                }
                            }
                        }
                        catch { /* Klient gry może być zajęty */ }
                    }
                    await Task.Delay(500);
                }
            });
        }

        private async void AutoPickToggleButton_Click(object sender, RoutedEventArgs e)
        {
            var btn = sender as System.Windows.Controls.Primitives.ToggleButton;
            if (btn?.IsChecked != true) return;

            await Task.Run(async () =>
            {
                // FLAGA BLOKUJĄCA SPAM INTENCJI - pamięta ostatnio obsłużone ID akcji
                int lastIntentActionId = -1;

                while (true)
                {
                    bool stillEnabled = false;
                    List<int> pickIds = new List<int>();
                    List<int> banIds = new List<int>();

                    if (lcuClient == null) break;

                    try
                    {
                        var res = await lcuClient.GetAsync($"https://127.0.0.1:{port}/lol-champ-select/v1/session");
                        if (res.IsSuccessStatusCode)
                        {
                            var session = JsonDocument.Parse(await res.Content.ReadAsStringAsync()).RootElement;
                            int myCellId = session.GetProperty("localPlayerCellId").GetInt32();
                            string timerPhase = session.GetProperty("timer").GetProperty("phase").GetString();

                            // WYKRYWANIE ROLI
                            var me = session.GetProperty("myTeam").EnumerateArray().FirstOrDefault(p => p.GetProperty("cellId").GetInt32() == myCellId);
                            string assignedRole = me.GetProperty("assignedPosition").GetString().ToUpper();

                            // Mapowanie roli na prefix list (LCU: UTILITY -> SUP, BOTTOM -> ADC)
                            string prefix = assignedRole switch
                            {
                                "TOP" => "TOP",
                                "JUNGLE" => "JNG",
                                "MIDDLE" => "MID",
                                "BOTTOM" => "BOT",
                                "UTILITY" => "SUP",
                                _ => "MID" // Fallback na MID
                            };

                            Dispatcher.Invoke(() =>
                            {
                                stillEnabled = AutoPickToggleButton.IsChecked ?? false;

                                // Pobieramy ID z list dynamicznie na podstawie roli
                                var picksBox = (ListBox)this.FindName($"{prefix}_Picks");
                                var bansBox = (ListBox)this.FindName($"{prefix}_Bans");

                                if (picksBox != null) pickIds = picksBox.Items.Cast<ChampionInfo>().Select(x => x.id).ToList();
                                if (bansBox != null) banIds = bansBox.Items.Cast<ChampionInfo>().Select(x => x.id).ToList();
                            });

                            if (!stillEnabled) break;

                            var actions = session.GetProperty("actions");
                            var lockedIds = new HashSet<int>();

                            foreach (var actionGroup in actions.EnumerateArray())
                                foreach (var action in actionGroup.EnumerateArray())
                                    if (action.GetProperty("completed").GetBoolean())
                                        lockedIds.Add(action.GetProperty("championId").GetInt32());

                            foreach (var player in session.GetProperty("myTeam").EnumerateArray())
                                lockedIds.Add(player.GetProperty("championId").GetInt32());
                            foreach (var player in session.GetProperty("theirTeam").EnumerateArray())
                                lockedIds.Add(player.GetProperty("championId").GetInt32());

                            foreach (var group in actions.EnumerateArray())
                            {
                                foreach (var act in group.EnumerateArray())
                                {
                                    int actorCellId = act.GetProperty("actorCellId").GetInt32();
                                    bool completed = act.GetProperty("completed").GetBoolean();
                                    bool isInProgress = act.GetProperty("isInProgress").GetBoolean();
                                    string type = act.GetProperty("type").GetString();
                                    int actId = act.GetProperty("id").GetInt32();

                                    if (actorCellId == myCellId && !completed)
                                    {
                                        int finalId = 0;
                                        if (type == "ban" && isInProgress && timerPhase == "BAN_PICK")
                                        {
                                            finalId = banIds.FirstOrDefault(id => !lockedIds.Contains(id));
                                            if (finalId > 0)
                                            {
                                                var body = new { championId = finalId, completed = true };
                                                await lcuClient.PatchAsync($"https://127.0.0.1:{port}/lol-champ-select/v1/session/actions/{actId}",
                                                    new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json"));

                                                bool isStealth = false;
                                                Dispatcher.Invoke(() => isStealth = StealthModePickBanCheck.IsChecked ?? false);

                                                if (isStealth == true)
                                                {
                                                    [System.Runtime.InteropServices.DllImport("user32.dll")]
                                                    static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

                                                    const int SW_MINIMIZE = 6;
                                                    var processes = System.Diagnostics.Process.GetProcessesByName("LeagueClientUx");
                                                    foreach (var p in processes)
                                                    {
                                                        ShowWindow(p.MainWindowHandle, SW_MINIMIZE);
                                                    }
                                                }
                                            }
                                        }
                                        else if (type == "pick")
                                        {
                                            // 1. FAZA INTENCJI (PLANNING) - WYKONA SIĘ TYLKO RAZ
                                            if (timerPhase == "PLANNING")
                                            {
                                                // Sprawdzamy czy ta akcja deklaracji nie była już wysłana
                                                if (actId != lastIntentActionId)
                                                {
                                                    finalId = pickIds.FirstOrDefault(id => !lockedIds.Contains(id));
                                                    if (finalId > 0)
                                                    {
                                                        var body = new { championId = finalId, completed = false };
                                                        var patchRes = await lcuClient.PatchAsync($"https://127.0.0.1:{port}/lol-champ-select/v1/session/actions/{actId}",
                                                            new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json"));

                                                        if (patchRes.IsSuccessStatusCode)
                                                        {
                                                            lastIntentActionId = actId; // Blokada przed ponownym wejściem w tym champ select
                                                        }
                                                    }
                                                }
                                            }
                                            // 2. FAZA WŁAŚCIWEGO PICKOWANIA (BAN_PICK + nasza kolej)
                                            else if (timerPhase == "BAN_PICK" && isInProgress)
                                            {
                                                finalId = pickIds.FirstOrDefault(id => !lockedIds.Contains(id));
                                                if (finalId > 0)
                                                {
                                                    var body = new { championId = finalId, completed = true };
                                                    await lcuClient.PatchAsync($"https://127.0.0.1:{port}/lol-champ-select/v1/session/actions/{actId}",
                                                        new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json"));

                                                    bool isStealth = false;
                                                    Dispatcher.Invoke(() => isStealth = StealthModePickBanCheck.IsChecked ?? false);

                                                    if (isStealth == true)
                                                    {
                                                        [System.Runtime.InteropServices.DllImport("user32.dll")]
                                                        static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

                                                        const int SW_MINIMIZE = 6;
                                                        var processes = System.Diagnostics.Process.GetProcessesByName("LeagueClientUx");
                                                        foreach (var p in processes)
                                                        {
                                                            ShowWindow(p.MainWindowHandle, SW_MINIMIZE);
                                                        }
                                                    }
                                                }
                                            }
                                        }
                                    }
                                }
                            }
                        }
                        else
                        {
                            // Gdy sesja nie istnieje (wyjście z lobby), resetujemy pamięć na następną grę
                            lastIntentActionId = -1;
                        }
                    }
                    catch { }
                    await Task.Delay(500);
                }
            });
        }



        private void MenuOpen_Click(object sender, RoutedEventArgs e)
        {
            // Przywraca okno i ustawia je na wierzchu
            this.Show();
            this.WindowState = WindowState.Normal;
            this.Activate();
        }
        private void HideToTray_Click(object sender, RoutedEventArgs e)
        {
            this.Hide(); // Ukrywa okno, zostaje tylko ikonka w trayu (którą już skonfigurowaliśmy)
        }

        private void Close_Click(object sender, RoutedEventArgs e)
        {
            System.Windows.Application.Current.Shutdown();
        }
        private void MenuExit_Click(object sender, RoutedEventArgs e)
        {
            // Całkowite zamknięcie aplikacji
            Application.Current.Shutdown();
        }
        // WYŚWIETLANIE PORTRETU
        private List<ChampionInfo> sortedAll; // Pole klasy na górze


        // --- RUNE EDITOR LOGIC ---
        private async void Path_Click(object sender, RoutedEventArgs e)
        {
            var btn = sender as Button;
            int styleId = int.Parse(btn.Tag.ToString());
            if (btn == null || lcuClient == null) return;

            bool isPrimary = ((UniformGrid)btn.Parent).Name == "PrimaryPathSelector";

            // Blokujemy UI tylko na moment pobrania głównej listy
            if (isPrimary)
            {        // Jeśli nowa główna == aktualna poboczna, resetujemy poboczną
                if (styleId == currentSecondaryStyleId)
                {
                    currentSecondaryStyleId = 0;
                    currentSelectedPerks[4] = 0;
                    currentSelectedPerks[5] = 0;
                    SecondaryTreePanel.Visibility = Visibility.Collapsed;
                    // Odznaczamy wszystkie ikony w pobocznym selektorze (C#)
                }
                currentPrimaryStyleId = styleId;
                PrimaryTreePanel.Visibility = Visibility.Visible;
                // Czyścimy rzędy główne (0-3)
                for (int i = 0; i < 4; i++) currentSelectedPerks[i] = 0;
            }
            else
            {
                if (styleId == currentPrimaryStyleId) return;
                currentSecondaryStyleId = styleId;
                SecondaryTreePanel.Visibility = Visibility.Visible;
                currentSelectedPerks[4] = 0;
                currentSelectedPerks[5] = 0;
            }
            // Wywołujemy odświeżanie dostępności ikon w selektorach
            UpdatePathAvailability();

            try
            {
                // 1. POBIERZ WSZYSTKIE DANE JEDNYM STRZAŁEM
                var stylesRes = await lcuClient.GetStringAsync($"https://127.0.0.1:{port}/lol-perks/v1/styles");
                var perksRes = await lcuClient.GetStringAsync($"https://127.0.0.1:{port}/lol-perks/v1/perks");

                var allPerks = JsonDocument.Parse(perksRes).RootElement.EnumerateArray().ToDictionary(x => x.GetProperty("id").GetInt32());
                var style = JsonDocument.Parse(stylesRes).RootElement.EnumerateArray().First(s => s.GetProperty("id").GetInt32() == styleId);
                var slots = style.GetProperty("slots").EnumerateArray().ToList();

                // Wybieramy odpowiednie rzędy z XAML
                // Zmieniamy UniformGrid[] na Panel[] – teraz obsłuży i StackPanel i UniformGrid
                Panel[] rows = isPrimary ? new Panel[] { Row0, Row1, Row2, Row3 } : new Panel[] { SecRow1, SecRow2, SecRow3 };


                for (int i = 0; i < rows.Length; i++)
                {
                    rows[i].Children.Clear();

                    // KLUCZ: Jeśli to poboczne drzewko, bierzemy sloty od 1 do 3 (pomijamy Keystone na indeksie 0)
                    int slotIndex = isPrimary ? i : i + 1;
                    var perks = slots[slotIndex].GetProperty("perks").EnumerateArray();

                    foreach (var perkIdProp in perks)
                    {
                        int pId = perkIdProp.GetInt32();

                        // 2. Ustawiamy rozmiar dynamicznie
                        bool isKeystone = (isPrimary && i == 0);
                        int size = isKeystone ? 60 : 45;
                        // Zapisujemy mapowanie rzędu (0,1,2,3 dla głównego | 1,2,3 dla pobocznego)
                        runeRowsMapping[pId] = slotIndex;

                        if (allPerks.TryGetValue(pId, out var perkData))
                        {
                            var rBtn = new Button
                            {
                                Tag = pId,
                                Width = size,
                                Height = size,
                                Margin = new Thickness(2),
                                Background = System.Windows.Media.Brushes.Transparent,
                                Cursor = Cursors.Hand
                            };
                            string iconPath = perkData.GetProperty("iconPath").GetString();

                            ControlTemplate template = new ControlTemplate(typeof(Button));
                            FrameworkElementFactory border = new FrameworkElementFactory(typeof(Border));
                            border.Name = "RuneBorder";
                            border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Button.BackgroundProperty));
                            border.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Button.BorderBrushProperty));
                            border.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Button.BorderThicknessProperty));
                            border.SetValue(Border.CornerRadiusProperty, new CornerRadius(25));

                            FrameworkElementFactory content = new FrameworkElementFactory(typeof(ContentPresenter));
                            content.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
                            content.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
                            border.AppendChild(content);

                            template.VisualTree = border;
                            rBtn.Template = template; // PRZYPISANIE SZABLONU

                            // Ładowanie obrazka z Twojej funkcji GetLcuImage
                            var img = new Image { Source = await GetLcuImage(iconPath) };
                            rBtn.Content = img;

                            rBtn.Click += (s, ev) =>
                            {
                                int selId = (int)((Button)s).Tag;
                                int row = GetRuneRow(selId); // Używamy Twojej funkcji do pobrania rzędu ze słownika

                                if (isPrimary)
                                {
                                    currentSelectedPerks[row] = selId;
                                }
                                else
                                {
                                    HandleSecondarySelection(selId, row);
                                }
                                RefreshRuneUI();
                            };
                            rows[i].Children.Add(rBtn);
                        }
                    }
                }
                RefreshRuneUI();
            }
            catch (Exception ex) { MessageBox.Show("LOADING ERROR." ); }

        }
        private int GetRuneRow(int runeId)
        {
            // Sprawdza w naszym słowniku (mappie), w którym rzędzie (0-3) jest ta runa
            if (runeRowsMapping.ContainsKey(runeId))
            {
                return runeRowsMapping[runeId];
            }
            return -1;
        }

        private void HandleSecondarySelection(int rId, int row)
        {
            int r1 = runeRowsMapping.ContainsKey(currentSelectedPerks[4]) ? runeRowsMapping[currentSelectedPerks[4]] : -1;
            int r2 = runeRowsMapping.ContainsKey(currentSelectedPerks[5]) ? runeRowsMapping[currentSelectedPerks[5]] : -1;
            if (row == r1) currentSelectedPerks[4] = rId;
            else if (row == r2) currentSelectedPerks[5] = rId;
            else { currentSelectedPerks[4] = currentSelectedPerks[5]; currentSelectedPerks[5] = rId; }
        }

        private void RefreshRuneUI()
        {
            // 1. GŁÓWNE DRZEWKO (Sloty 0-3)
            Panel[] primaryRows = { Row0, Row1, Row2, Row3 };
            for (int i = 0; i < primaryRows.Length; i++)
            {
                if (primaryRows[i] == null) continue;
                foreach (Button btn in primaryRows[i].Children)
                {
                    // Sprawdzamy czy ID przycisku zgadza się z ID w slocie odpowiadającym temu rzędowi
                    bool isSelected = currentSelectedPerks[i] == (int)btn.Tag;
                    btn.BorderBrush = isSelected ? System.Windows.Media.Brushes.Gold : System.Windows.Media.Brushes.Transparent;
                    btn.BorderThickness = new Thickness(isSelected ? 2 : 0);
                }
            }

            // 2. POBOCZNE DRZEWKO (Sloty 4-5)
            Panel[] secondaryRows = { SecRow1, SecRow2, SecRow3 };
            foreach (var row in secondaryRows)
            {
                if (row == null) continue;
                foreach (Button btn in row.Children)
                {
                    // Tutaj używamy Contains, bo te 2 runy mogą być w dowolnych 2 z 3 rzędów
                    bool isSelected = (currentSelectedPerks[4] == (int)btn.Tag || currentSelectedPerks[5] == (int)btn.Tag);
                    btn.BorderBrush = isSelected ? System.Windows.Media.Brushes.Gold : System.Windows.Media.Brushes.Transparent;
                    btn.BorderThickness = new Thickness(isSelected ? 2 : 0);
                }
            }

            // 3. STATYSTYKI / SHARDY (Sloty 6-8)
            UniformGrid[] shardRows = { ShardRow1, ShardRow2, ShardRow3 };
            for (int i = 0; i < 3; i++)
            {
                if (shardRows[i] == null) continue;
                int targetSlot = 6 + i; // Odpowiada slotom 6, 7, 8
                foreach (Button btn in shardRows[i].Children)
                {
                    bool isSelected = currentSelectedPerks[targetSlot] == (int)btn.Tag;
                    btn.BorderBrush = isSelected ? System.Windows.Media.Brushes.Gold : System.Windows.Media.Brushes.Transparent;
                    btn.BorderThickness = new Thickness(isSelected ? 2 : 0);
                }
            }
        }



        private async Task<BitmapImage> GetLcuImage(string path)
        {
            if (lcuClient == null || string.IsNullOrEmpty(port))
            {
                return null;
            }
            try
            {
                var res = await lcuClient.GetAsync($"https://127.0.0.1:{port}{path.ToLower()}");
                if (res.IsSuccessStatusCode)
                {
                    var bmp = new BitmapImage(); bmp.BeginInit(); bmp.StreamSource = new MemoryStream(await res.Content.ReadAsByteArrayAsync()); bmp.CacheOption = BitmapCacheOption.OnLoad; bmp.EndInit(); return bmp;
                }
            }
            catch { }
            return null;
        }

        private void SaveRunePreset_Click(object sender, RoutedEventArgs e)
        {
            if (RuneChampCombo.SelectedValue is int id)
            {
                // Sprawdź czy jakikolwiek slot jest pusty (równy 0)
                if (currentSelectedPerks.Any(perkId => perkId == 0) || currentPrimaryStyleId == 0 || currentSecondaryStyleId == 0)
                {
                    RuneStatusText.Text = "ERROR: PICK ALL 9 RUNES!";
                    RuneStatusText.Foreground = System.Windows.Media.Brushes.Red;
                    return;
                }

                // Jeśli wszystko wybrane - zapisujemy
                var preset = new ChampionRunes
                {
                    ChampionId = id,
                    PrimaryStyleId = currentPrimaryStyleId,
                    SubStyleId = currentSecondaryStyleId,
                    SelectedPerks = new List<int>(currentSelectedPerks),
                    SpellD = selectedSpellD,
                    SpellF = selectedSpellF
                };

                savedPresets.RemoveAll(x => x.ChampionId == id);
                savedPresets.Add(preset);
                File.WriteAllText(configPath, JsonSerializer.Serialize(savedPresets));

                RuneStatusText.Text = "Zestaw zapisany pomyślnie!";
                RuneStatusText.Foreground = System.Windows.Media.Brushes.LightGreen;
            }
            Dispatcher.BeginInvoke(new Action(() => RefreshAllPickListsColors()), System.Windows.Threading.DispatcherPriority.Background);

        }


        private async Task ApplySavedRunes(int champId)
        {
            var p = savedPresets.FirstOrDefault(x => x.ChampionId == champId);
            if (p == null) return;
            string championName = "x";

            try
            {
                // --- 1. USTAWIANIE CZARÓW (PATCH) ---
                var spellData = new { spell1Id = p.SpellD, spell2Id = p.SpellF };
                await lcuClient.PatchAsync($"https://127.0.0.1:{port}/lol-champ-select/v1/session/my-selection",
                    new StringContent(JsonSerializer.Serialize(spellData), Encoding.UTF8, "application/json"));

                // --- 2. POBIERANIE NAZWY CHAMPIONA ---
                try
                {
                    var res = await lcuClient.GetStringAsync($"https://127.0.0.1:{port}/lol-game-data/assets/v1/champions/{champId}.json");
                    using var doc = JsonDocument.Parse(res);
                    championName = doc.RootElement.GetProperty("name").GetString();
                }
                catch { championName = "?"; }

                // --- 3. LOGIKA RUN (EDYTOR/KREATOR) ---
                int pageId = -1;
                try
                {
                    // Próbujemy pobrać aktualną stronę
                    var currentPageRaw = await lcuClient.GetStringAsync($"https://127.0.0.1:{port}/lol-perks/v1/currentpage");
                    using var pageDoc = JsonDocument.Parse(currentPageRaw);

                    // Sprawdzamy czy strona jest edytowalna (nie-Riotowa)
                    if (pageDoc.RootElement.GetProperty("isEditable").GetBoolean())
                    {
                        pageId = pageDoc.RootElement.GetProperty("id").GetInt32();
                    }
                }
                catch { /* Brak stron lub błąd pobierania - przejdziemy do POST */ }

                var runePageData = new
                {
                    name = "RUNES: " + championName,
                    primaryStyleId = p.PrimaryStyleId,
                    subStyleId = p.SubStyleId,
                    selectedPerkIds = p.SelectedPerks.ToArray(),
                    current = true
                };

                string json = JsonSerializer.Serialize(runePageData);
                var content = new StringContent(json, Encoding.UTF8, "application/json");

                bool success = false;

                if (pageId != -1)
                {
                    // Próba aktualizacji istniejącej strony (PUT)
                    var putRes = await lcuClient.PutAsync($"https://127.0.0.1:{port}/lol-perks/v1/pages/{pageId}", content);
                    success = putRes.IsSuccessStatusCode;
                }

                if (!success)
                {
                    // Jeśli nie było strony lub PUT zawiódł -> Tworzymy nową (POST)
                    var postRes = await lcuClient.PostAsync($"https://127.0.0.1:{port}/lol-perks/v1/pages", content);
                    success = postRes.IsSuccessStatusCode;
                }

                // --- 4. STATUS ---
                Dispatcher.Invoke(() =>
                {
                    if (success)
                        Output.Text = $"SAVED RUNES AND SPELLS FOR: {championName}";
                    else
                        Output.Text = "ERROR UNABLE TO SAVE RUNES.";
                });
            }
            catch (Exception ex)
            {
                Dispatcher.Invoke(() => Output.Text = "ERROR ApplyRunes.");
            }
        }

        private void ChampSearchBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            string filter = ChampSearchBox.Text.ToLower();

            // Jeśli wpisałeś min. 1 znak, szukamy
            if (!string.IsNullOrWhiteSpace(filter) && sortedAll != null)
            {
                var suggestions = sortedAll.Where(c => c.name.ToLower().Contains(filter)).ToList();
                if (suggestions.Any())
                {
                    ChampSuggestions.ItemsSource = suggestions;
                    ChampPopup.IsOpen = true;
                    return;
                }
            }
            ChampPopup.IsOpen = false;
        }

        private void ChampSuggestions_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (ChampSuggestions.SelectedItem is ChampionInfo selected)
            {
                // 1. Wpisz nazwę do pola tekstowego
                ChampSearchBox.Text = selected.name;

                // 2. KLUCZ: Ustaw to samo w ukrytym ComboBoxie!
                AllChampsCombo.SelectedItem = selected;

                // 3. Zamknij dymek
                ChampPopup.IsOpen = false;
            }
        }
        private void RuneSearchBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            string filter = RuneSearchBox.Text.ToLower();

            // Jeśli tekst jest wpisany, szukamy w Twojej liście sortedAll
            if (!string.IsNullOrWhiteSpace(filter) && sortedAll != null)
            {
                var suggestions = sortedAll.Where(c => c.name.ToLower().Contains(filter)).ToList();
                if (suggestions.Any())
                {
                    RuneChampSuggestions.ItemsSource = suggestions;
                    RuneChampPopup.IsOpen = true;
                    return;
                }
            }
            RuneChampPopup.IsOpen = false;
        }

        private void RuneChampSuggestions_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (RuneChampSuggestions.SelectedItem is ChampionInfo selected)
            {
                // 1. Ustawiamy tekst w szukajce
                RuneSearchBox.Text = selected.name;

                // 2. KLUCZ: Ustawiamy SelectedValue w ukrytym Combo (Twoja funkcja tego wymaga!)
                RuneChampCombo.SelectedValue = selected.id;
                RuneChampCombo.SelectedItem = selected;

                // 3. Wywołujemy ręcznie Twoją funkcję (przekazujemy null jako event args)
                RuneChampCombo_SelectionChanged(null, null);

                // 4. Czyścimy i zamykamy
                RuneChampPopup.IsOpen = false;
                RuneChampSuggestions.SelectedItem = null;
            }
        }


        // --- HELPERS ---
        private async void RuneChampCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (RuneChampCombo.SelectedValue is int id)
            {
                SetChampImageFromLCU(id);

                // Szukamy zapisanego presetu
                var preset = savedPresets.FirstOrDefault(x => x.ChampionId == id);
                if (preset != null)
                {
                    // Ładujemy dane do zmiennych
                    currentPrimaryStyleId = preset.PrimaryStyleId;
                    currentSecondaryStyleId = preset.SubStyleId;
                    currentSelectedPerks = new List<int>(preset.SelectedPerks);

                    // Wywołujemy generowanie przycisków dla zapisanych ścieżek
                    await LoadRuneTree(currentPrimaryStyleId, true);
                    await LoadRuneTree(currentSecondaryStyleId, false);
                    UpdatePathAvailability();

                    RuneStatusText.Text = "Załadowano zapisany zestaw.";
                    RuneStatusText.Foreground = System.Windows.Media.Brushes.Green;
                    selectedSpellD = preset.SpellD > 0 ? preset.SpellD : 4;
                    selectedSpellF = preset.SpellF > 0 ? preset.SpellF : 14;

                    await RefreshSpellIcons();
                }
                else
                {
                    // Resetujemy edytor jeśli brak zapisu
                    selectedSpellD = 14; // Ignite
                    selectedSpellF = 4;  // Flash
                    await RefreshSpellIcons();
                    ResetRuneEditor();
                    RuneStatusText.Text = "Brak zapisanych run dla tego championa.";
                    RuneStatusText.Foreground = System.Windows.Media.Brushes.Orange;
                }
                RefreshRuneUI();
            }
        }
        private readonly SemaphoreSlim _runeLock = new SemaphoreSlim(1, 1);

        // Funkcje pomocnicze
        private async Task LoadRuneTree(int styleId, bool isPrimary)
        {
            await _runeLock.WaitAsync();

            if (styleId <= 0) return;

            try
            {
                // 1. Pobierz dane (identycznie jak w Twoim Path_Click)
                var stylesRes = await lcuClient.GetStringAsync($"https://127.0.0.1:{port}/lol-perks/v1/styles");
                var perksRes = await lcuClient.GetStringAsync($"https://127.0.0.1:{port}/lol-perks/v1/perks");

                var allPerks = JsonDocument.Parse(perksRes).RootElement.EnumerateArray().ToDictionary(x => x.GetProperty("id").GetInt32());
                var style = JsonDocument.Parse(stylesRes).RootElement.EnumerateArray().First(s => s.GetProperty("id").GetInt32() == styleId);
                var slots = style.GetProperty("slots").EnumerateArray().ToList();

                // 2. Wybierz kontenery
                Panel[] rows = isPrimary ? new[] { Row0, Row1, Row2, Row3 } : new[] { SecRow1, SecRow2, SecRow3 };
                if (isPrimary) PrimaryTreePanel.Visibility = Visibility.Visible;
                else SecondaryTreePanel.Visibility = Visibility.Visible;

                // 3. Generuj przyciski
                for (int i = 0; i < rows.Length; i++)
                {
                    rows[i].Children.Clear();
                    int slotIndex = isPrimary ? i : i + 1; // Logika pomijania Keystone w pobocznym
                    var perks = slots[slotIndex].GetProperty("perks").EnumerateArray();

                    foreach (var perkIdProp in perks)
                    {
                        int pId = perkIdProp.GetInt32();
                        runeRowsMapping[pId] = slotIndex;

                        if (allPerks.TryGetValue(pId, out var perkData))
                        {
                            var rBtn = new Button
                            {
                                Tag = pId,
                                Width = 45,
                                Height = 45,
                                Margin = new Thickness(2),
                                Background = System.Windows.Media.Brushes.Transparent,
                                Cursor = Cursors.Hand
                            };
                            ControlTemplate template = new ControlTemplate(typeof(Button));
                            FrameworkElementFactory border = new FrameworkElementFactory(typeof(Border));
                            border.Name = "RuneBorder";
                            border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Button.BackgroundProperty));
                            border.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Button.BorderBrushProperty));
                            border.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Button.BorderThicknessProperty));
                            border.SetValue(Border.CornerRadiusProperty, new CornerRadius(25));

                            FrameworkElementFactory content = new FrameworkElementFactory(typeof(ContentPresenter));
                            content.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
                            content.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
                            border.AppendChild(content);

                            template.VisualTree = border;
                            rBtn.Template = template; // PRZYPISANIE SZABLONU

                            string iconPath = perkData.GetProperty("iconPath").GetString();
                            rBtn.Content = new Image { Source = await GetLcuImage(iconPath) };

                            // Logika kliknięcia zostaje taka sama
                            rBtn.Click += (s, ev) =>
                            {
                                int selId = (int)((Button)s).Tag;
                                int row = GetRuneRow(selId);
                                if (isPrimary) currentSelectedPerks[row] = selId;
                                else HandleSecondarySelection(selId, row);
                                RefreshRuneUI();
                            };
                            rows[i].Children.Add(rBtn);
                        }
                    }
                }
            }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine("ERROR LoadRuneTree"); }
            finally
            {
                _runeLock.Release();
            }
        }

        private void ResetRuneEditor()
        {
            currentPrimaryStyleId = 0;
            currentSecondaryStyleId = 0;
            currentSelectedPerks = Enumerable.Repeat(0, 9).ToList();
            PrimaryTreePanel.Visibility = Visibility.Collapsed;
            SecondaryTreePanel.Visibility = Visibility.Collapsed;
            UpdatePathAvailability();
        }

        private async void SetChampImageFromLCU(int id)
        {
            SelectedChampImage.Source = await GetLcuImage($"/lol-game-data/assets/v1/champion-icons/{id}.png");
            // 1. Pobieramy dane championa, żeby znać jego "alias" (nazwę techniczną np. "Aatrox")
            var champDataRaw = await lcuClient.GetStringAsync($"https://127.0.0.1:{port}/lol-game-data/assets/v1/champions/{id}.json");
            using var doc = JsonDocument.Parse(champDataRaw);
            string alias = doc.RootElement.GetProperty("alias").GetString().ToLower(); // np. "lux" lub "aatrox"

            // 2. Składamy Twoją sprawdzoną ścieżkę
            // Używamy aliasu zamiast ID, bo tak LCU trzyma pliki uncentered
            SelectedChampBackground.Source = await GetLcuImage($"/lol-game-data/assets/assets/characters/{alias}/skins/base/images/{alias}_splash_uncentered_0.jpg");

        }
        private async void LoadShardsUI()
        {
            // Mapa: ID statystyki -> Nazwa pliku JPG/PNG (bez "statmods" na początku, bo dodamy to w ścieżce)
            var shardNames = new Dictionary<int, string>
    {
        { 5008, "adaptiveforceicon" },
        { 5005, "attackspeedicon" },
        { 5007, "cdrscalingicon" },      // Skill Haste / CDR
        { 5002, "armoricon" },           // Dodaj jeśli masz, lub użyj health
        { 5003, "magicresicon" },        // Dodaj jeśli masz
        { 5001, "healthplusicon" },   // Zdrowie skalowane
        { 5011, "healthscalingicon" },      // Zdrowie stałe
        { 5013, "tenacityicon" },        // Nieustępliwość
        { 5010, "movementspeedicon" }    // Prędkość ruchu
    };

            int[][] shards = {
        new[] { 5008, 5005, 5007 }, // Rząd 1
        new[] { 5008, 5010, 5001 }, // Rząd 2 (np. Adaptive, MS, Tenacity)
        new[] { 5011, 5013, 5001 }  // Rząd 3 (np. Health+, Health Scaling, Armor)
    };

            UniformGrid[] rows = { ShardRow1, ShardRow2, ShardRow3 };

            for (int i = 0; i < 3; i++)
            {
                rows[i].Children.Clear();
                foreach (int sId in shards[i])
                {
                    var btn = new Button
                    {
                        Tag = sId,
                        Width = 35,
                        Height = 35,
                        Margin = new Thickness(2),
                        Background = System.Windows.Media.Brushes.Transparent,
                        BorderThickness = new Thickness(0),
                        Cursor = Cursors.Hand
                    };

                    ControlTemplate template = new ControlTemplate(typeof(Button));
                    FrameworkElementFactory border = new FrameworkElementFactory(typeof(Border));
                    border.Name = "RuneBorder";
                    border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Button.BackgroundProperty));
                    border.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Button.BorderBrushProperty));
                    border.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Button.BorderThicknessProperty));
                    border.SetValue(Border.CornerRadiusProperty, new CornerRadius(25));

                    FrameworkElementFactory content = new FrameworkElementFactory(typeof(ContentPresenter));
                    content.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
                    content.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
                    border.AppendChild(content);

                    // DODANIE HOVERA (Szare tło zamiast białego)
                    Trigger mouseOverTrigger = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
                    mouseOverTrigger.Setters.Add(new Setter(Border.BackgroundProperty, new SolidColorBrush(Color.FromArgb(80, 255, 255, 255)), "RuneBorder"));
                    mouseOverTrigger.Setters.Add(new Setter(Border.BorderBrushProperty, Brushes.Gold, "RuneBorder"));

                    template.VisualTree = border;
                    template.Triggers.Add(mouseOverTrigger);
                    btn.Template = template; // PRZYPISANIE SZABLONU

                    // Budujemy ścieżkę na podstawie Twojego znaleziska
                    string fileName = shardNames.ContainsKey(sId) ? shardNames[sId] : "adaptiveforceicon";
                    string shardPath = $"/lol-game-data/assets/v1/perk-images/statmods/statmods{fileName}.png";

                    var imgSource = await GetLcuImage(shardPath);

                    if (imgSource != null)
                    {
                        btn.Content = new Image { Source = imgSource };
                    }
                    else
                    {
                        // Fallback do Community Dragon z nową ścieżką
                        string webUrl = $"https://raw.communitydragon.org{fileName}.png";
                        btn.Content = new Image { Source = new BitmapImage(new Uri(webUrl)) };
                    }

                    int rowIndex = i;
                    btn.Click += (s, e) =>
                    {
                        // Zapisujemy ID do odpowiedniego slotu (6, 7 lub 8)
                        currentSelectedPerks[6 + rowIndex] = sId;
                        RefreshRuneUI();
                    };
                    rows[i].Children.Add(btn);
                }
            }
        }


        private async void LoadPathIcons()
        {
            // Mapa ID -> Nazwa pliku w Twoim kliencie gry
            var paths = new Dictionary<int, string> {
                { 8000, "7201_precision" },
                { 8100, "7200_domination" },
                { 8200, "7202_sorcery" },
                { 8400, "7204_resolve" },
                { 8300, "7203_whimsy" }
            };

            var selectors = new[] { PrimaryPathSelector, SecondaryPathSelector };

            foreach (var selector in selectors)
            {
                if (selector == null) continue;
                foreach (Button btn in selector.Children)
                {
                    if (btn.Tag != null && int.TryParse(btn.Tag.ToString(), out int id))
                    {
                        // Ścieżka ZAWSZE działająca w LCU
                        string lcuPath = $"/lol-game-data/assets/v1/perk-images/styles/{paths[id]}.png";

                        var img = btn.Content as Image;
                        img?.Source = await GetLcuImage(lcuPath);
                    }
                }
            }
        }
        private void UpdatePathAvailability()
        {
            var primaryButtons = PrimaryPathSelector.Children.OfType<Button>().ToList();
            var secondaryButtons = SecondaryPathSelector.Children.OfType<Button>().ToList();

            // Szablon, który pozwala na wyświetlanie ramek i usuwa biały kolor Windowsa
            ControlTemplate pathTemplate = CreatePathButtonTemplate();

            // 1. OZŁACANIE GŁÓWNEJ ŚCIEŻKI
            foreach (var btn in primaryButtons)
            {
                btn.Template = pathTemplate; // Wymuszamy mroczny szablon
                int styleId = Convert.ToInt32(btn.Tag);
                bool isSelected = styleId == currentPrimaryStyleId;

                btn.BorderBrush = isSelected ? System.Windows.Media.Brushes.Gold : System.Windows.Media.Brushes.Transparent;
                btn.BorderThickness = new Thickness(isSelected ? 2 : 0);
                btn.Cursor = System.Windows.Input.Cursors.Hand;
                btn.Background = System.Windows.Media.Brushes.Transparent;
            }

            // 2. OZŁACANIE I WYSZARZANIE POBOCZNEJ ŚCIEŻKI
            foreach (var btn in secondaryButtons)
            {
                btn.Template = pathTemplate;
                int styleId = Convert.ToInt32(btn.Tag);
                bool isSelected = styleId == currentSecondaryStyleId;
                bool isConflict = styleId == currentPrimaryStyleId;

                btn.BorderBrush = isSelected ? System.Windows.Media.Brushes.Gold : System.Windows.Media.Brushes.Transparent;
                btn.BorderThickness = new Thickness(isSelected ? 2 : 0);
                btn.Cursor = System.Windows.Input.Cursors.Hand;

                if (isConflict)
                {
                    btn.IsEnabled = false;
                    btn.Opacity = 0.2; // Mocniej przyciemnione
                }
                else
                {
                    btn.IsEnabled = true;
                    btn.Opacity = isSelected ? 1.0 : 0.6; // Niewybrane są lekko przezroczyste
                }
            }
        }

        // Pomocnicza funkcja tworząca mroczny szablon przycisku w locie
        private ControlTemplate CreatePathButtonTemplate()
        {
            FrameworkElementFactory border = new FrameworkElementFactory(typeof(Border));
            border.Name = "border";
            border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Button.BackgroundProperty));
            border.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Button.BorderBrushProperty));
            border.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Button.BorderThicknessProperty));
            border.SetValue(Border.CornerRadiusProperty, new CornerRadius(5));
            border.SetValue(Border.PaddingProperty, new Thickness(2));

            FrameworkElementFactory content = new FrameworkElementFactory(typeof(ContentPresenter));
            content.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            content.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
            border.AppendChild(content);

            return new ControlTemplate(typeof(Button)) { VisualTree = border };
        }

        private async void AutoRunesToggleButton_Click(object sender, RoutedEventArgs e)
        {
            var btn = sender as ToggleButton;
            if (btn?.IsChecked != true) return;

            await Task.Run(async () =>
            {
                int lastLockedChampId = 0; // Zapobiega ciągłemu wysyłaniu tych samych run

                while (true)
                {
                    bool stillOn = false;
                    Dispatcher.Invoke(() => stillOn = btn.IsChecked ?? false);
                    if (!stillOn) break;

                    if (lcuClient != null)
                    {
                        try
                        {
                            var res = await lcuClient.GetAsync($"https://127.0.0.1:{port}/lol-champ-select/v1/session");
                            if (res.IsSuccessStatusCode)
                            {
                                var session = JsonDocument.Parse(await res.Content.ReadAsStringAsync()).RootElement;
                                int myCellId = session.GetProperty("localPlayerCellId").GetInt32();

                                // Szukamy siebie w zespole, aby sprawdzić czy mamy Lock-in
                                var me = session.GetProperty("myTeam").EnumerateArray()
                                                .FirstOrDefault(p => p.GetProperty("cellId").GetInt32() == myCellId);

                                int currentChampId = me.GetProperty("championId").GetInt32();

                                // Sprawdzamy czy postać jest zablokowana (poza fazą intent)
                                // W sesji LCU szukamy akcji 'pick' dla nas, która jest 'completed'
                                bool isLocked = false;
                                foreach (var group in session.GetProperty("actions").EnumerateArray())
                                    foreach (var act in group.EnumerateArray())
                                        if (act.GetProperty("actorCellId").GetInt32() == myCellId &&
                                            act.GetProperty("type").GetString() == "pick" &&
                                            act.GetProperty("completed").GetBoolean())
                                            isLocked = true;

                                if (isLocked && currentChampId > 0 && currentChampId != lastLockedChampId)
                                {
                                    await ApplySavedRunes(currentChampId);
                                    lastLockedChampId = currentChampId; // Oznaczamy jako załatwione
                                    Dispatcher.Invoke(() => Output.Text = $"APPLIED AUTO RUNES!");
                                }
                            }
                            else
                            {
                                // Jeśli nie ma sesji (koniec draftu), resetujemy ID
                                lastLockedChampId = 0;
                            }
                        }
                        catch { }
                    }
                    await Task.Delay(1500); // Sprawdzaj co sekundę
                }
            });
        }
        private async Task ApplyAutoSkin(int champId)
        {
            string mode = "";
            Dispatcher.Invoke(() => mode = (AutoSkinModeCombo.SelectedItem as ComboBoxItem)?.Tag.ToString());
            if (mode == "Off") return;

            try
            {
                // 1. Pobierz wszystkie skiny do tego championa, które posiadasz
                // Korzystamy z endpointu inwentarza LCU
                var res = await lcuClient.GetStringAsync($"https://127.0.0.1:{port}/lol-champions/v1/inventories/{summonerId}/champions/{champId}/skins");
                using var doc = JsonDocument.Parse(res);

                // Filtrujemy tylko te, które są 'owned' (posiadane)
                var ownedSkins = doc.RootElement.EnumerateArray()
                    .Where(s => s.GetProperty("ownership").GetProperty("owned").GetBoolean())
                    .ToList();
                if (!ownedSkins.Any()) return;
                JsonElement selectedSkin;

                // 2. Wybierz skina zgodnie z trybem
                if (mode == "Random")
                {
                    selectedSkin = ownedSkins[new Random().Next(ownedSkins.Count)];
                }
                else if (mode == "Drip")
                {
                    selectedSkin = ownedSkins.OrderByDescending(s =>
                    {
                        string r = "Common";

                        // LCU bywa kapryśne - sprawdzamy strukturę rarity -> rarity
                        if (s.TryGetProperty("rarity", out var rarityObj))
                        {
                            if (rarityObj.ValueKind == JsonValueKind.Object && rarityObj.TryGetProperty("rarity", out var innerRarity))
                            {
                                r = innerRarity.GetString() ?? "Common";
                            }
                            else
                            {
                                r = rarityObj.GetString() ?? "Common";
                            }
                        }

                        // Czyścimy prefiks 'k' (np. kLegendary -> Legendary)
                        if (r.StartsWith("k")) r = r.Substring(1);
                        if (r == "NoRarity" || string.IsNullOrEmpty(r)) r = "Common";

                        // Używamy Twojego słownika rarityRank
                        return rarityRank.GetValueOrDefault(r, 0);
                    })
                    .ThenByDescending(s => s.GetProperty("id").GetInt32()) // Drugi priorytet: nowszy id
                    .First();
                }

                else // Newest
                {
                    selectedSkin = ownedSkins.OrderByDescending(s => s.GetProperty("id").GetInt32()).First();
                }

                int skinId = selectedSkin.GetProperty("id").GetInt32();
                // 3. Wyślij wybór do LCU
                var body = new { selectedSkinId = skinId };
                var content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
                await lcuClient.PatchAsync($"https://127.0.0.1:{port}/lol-champ-select/v1/session/my-selection", content);
            }
            catch { /* Klient gry mógł jeszcze nie załadować skinów */ }
        }

        private async void AutoSkinToggleButton_Click(object sender, RoutedEventArgs e)
        {
            var btn = sender as System.Windows.Controls.Primitives.ToggleButton;
            if (btn?.IsChecked != true) return;

            await Task.Run(async () =>
            {
                int lastProcessedChampId = 0; // Zapobiega spamowaniu LCU tym samym skinem

                while (true)
                {
                    bool stillOn = false;
                    Dispatcher.Invoke(() => stillOn = btn.IsChecked ?? false);
                    if (!stillOn) break;

                    try
                    {
                        var res = await lcuClient.GetAsync($"https://127.0.0.1:{port}/lol-champ-select/v1/session");
                        if (res.IsSuccessStatusCode)
                        {
                            var session = JsonDocument.Parse(await res.Content.ReadAsStringAsync()).RootElement;
                            int myCellId = session.GetProperty("localPlayerCellId").GetInt32();

                            // Szukamy siebie w Teamie
                            var me = session.GetProperty("myTeam").EnumerateArray()
                                            .FirstOrDefault(p => p.GetProperty("cellId").GetInt32() == myCellId);

                            int currentChampId = me.GetProperty("championId").GetInt32();

                            // SPRAWDZAMY CZY POSTAĆ JEST ZABLOKOWANA (Lock-in)
                            bool isLocked = false;
                            foreach (var group in session.GetProperty("actions").EnumerateArray())
                                foreach (var act in group.EnumerateArray())
                                    if (act.GetProperty("actorCellId").GetInt32() == myCellId &&
                                        act.GetProperty("type").GetString() == "pick" &&
                                        act.GetProperty("completed").GetBoolean())
                                        isLocked = true;

                            // Jeśli zablokowałeś postać i jeszcze nie ustawiliśmy skina dla tego champa w tym lobby
                            if (isLocked && currentChampId > 0 && currentChampId != lastProcessedChampId)
                            {
                                await Task.Delay(500); // Mały delay, żeby klient gry przetrawił lock-in
                                await ApplyAutoSkin(currentChampId);
                                lastProcessedChampId = currentChampId;
                            }
                        }
                        else
                        {
                            lastProcessedChampId = 0; // Resetujemy poza lobby
                        }
                    }
                    catch { }
                    await Task.Delay(1000); // Sprawdzaj status co sekundę
                }
            });
        }

        public class LcuSpellData
        {
            public double id { get; set; }
            public string iconPath { get; set; } // Zawiera ścieżkę typu /lol-game-data/assets/...
        }

        private void SaveDraftSettings()
        {
            var config = new DraftConfig();
            string[] roles = { "TOP", "JNG", "MID", "BOT", "SUP" };

            foreach (var r in roles)
            {
                var picks = (ListBox)this.FindName($"{r}_Picks");
                var bans = (ListBox)this.FindName($"{r}_Bans");

                config.Picks[r] = picks.Items.Cast<ChampionInfo>().Select(x => x.id).ToList();
                config.Bans[r] = bans.Items.Cast<ChampionInfo>().Select(x => x.id).ToList();
            }
            File.WriteAllText("draft_config.json", JsonSerializer.Serialize(config));
        }
        private void LoadDraftSettings()
        {
            if (!File.Exists("draft_config.json")) return;
            try
            {
                var config = JsonSerializer.Deserialize<DraftConfig>(File.ReadAllText("draft_config.json"));
                string[] roles = { "TOP", "JNG", "MID", "BOT", "SUP" };
                string[] types = { "Picks", "Bans" };

                foreach (var r in roles)
                {
                    foreach (var t in types)
                    {
                        var lb = (ListBox)this.FindName($"{r}_{t}");
                        var ids = t == "Picks" ? config.Picks[r] : config.Bans[r];

                        foreach (int id in ids)
                        {
                            var champ = sortedAll.FirstOrDefault(c => c.id == id);
                            if (champ != null) lb.Items.Add(champ);
                        }
                    }
                }
            }
            catch { }
        }


    }
}
