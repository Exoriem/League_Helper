using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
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

    public partial class MainWindow : Window
    {
        public class DataDragonResponse
        {
            public Dictionary<string, ChampionData> data { get; set; }
        }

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

        public MainWindow()
        {
            InitializeComponent();
            Loaded += MainWindow_Loaded;
        }

        private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
        {
            try
            {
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
                skinList = skinList.OrderBy(x => x.Name).ToList();
                SkinsList.ItemsSource = skinList;
                int totalRp = skinList.Sum(x => x.RpPrice);
                SkinsSummaryText.Text = $"Łączna wartość: {totalRp} RP | Posiadane: {skinList.Count}";

                // --- CZĘŚĆ 1: POBIERANIE NAZW (Z INTERNETU) ---
                // --- POBIERANIE WSZYSTKICH CHAMPIONÓW Z KLIENTA (LCU) ---
                if (lcuClient != null)
                {
                    try
                    {
                        // 1. Najpierw pobieramy dane o aktualnym graczu, aby mieć summonerId
                        var summonerRes = await lcuClient.GetStringAsync($"https://127.0.0.1:{port}/lol-summoner/v1/current-summoner");
                        using var summonerJson = JsonDocument.Parse(summonerRes);
                        long summonerId = summonerJson.RootElement.GetProperty("summonerId").GetInt64();

                        // 2. Pobieramy pełną listę championów z inwentarza (wszystkie postacie w grze)
                        var allChampsRes = await lcuClient.GetStringAsync($"https://127.0.0.1:{port}/lol-champions/v1/inventories/{summonerId}/champions-minimal");

                        using var doc = JsonDocument.Parse(allChampsRes);
                        var allChampsList = new List<ChampionInfo>();

                        foreach (var champ in doc.RootElement.EnumerateArray())
                        {
                            int id = champ.GetProperty("id").GetInt32();
                            string name = champ.GetProperty("name").GetString();

                            // ID 0 lub ujemne to zazwyczaj błędy/puste sloty
                            if (id > 0)
                            {
                                allChampsList.Add(new ChampionInfo { id = id, name = name });
                            }
                        }

                        var sortedChamps = allChampsList.OrderBy(c => c.name).ToList();

                        // 3. Przypisujemy do ComboBoxów
                        AllChampsCombo.ItemsSource = sortedChamps;
                        RuneChampCombo.ItemsSource = sortedChamps;
                    }
                    catch (Exception ex)
                    {
                        Output.Text = "Błąd pobierania championów z LCU: " + ex.Message;
                    }
                }

            }
            catch (Exception ex)
            {
                Output.Text = ex.ToString();
            }
        }

        private void SkinsListColumnHeader_Click(object sender, RoutedEventArgs e)
        {
            if (e.OriginalSource is System.Windows.Controls.GridViewColumnHeader header)
            {
                var headerName = header.Column.Header.ToString();
                var list = ((List<SkinItem>)SkinsList.ItemsSource).ToList();

                switch (headerName)
                {
                    case "Nazwa":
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

                    case "Cena RP":
                        list = list.OrderByDescending(x => x.RpPrice).ToList();
                        break;
                }
                SkinsList.ItemsSource = list;
            }
        }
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

                                // KLUCZOWA POPRAWKA:
                                // 1. Sprawdzamy czy państwo (state) to "InProgress" - czyli okno akceptacji faktycznie jest na ekranie.
                                // 2. Sprawdzamy czy nasza odpowiedź to nadal "None" - czyli jeszcze nie zaakceptowaliśmy.

                                string state = root.GetProperty("state").GetString();
                                string playerResponse = root.GetProperty("playerResponse").GetString();

                                if (state == "InProgress" && playerResponse == "None")
                                {
                                    var acceptRes = await lcuClient.PostAsync($"https://127.0.0.1:{port}/lol-matchmaking/v1/ready-check/accept", null);

                                    if (acceptRes.IsSuccessStatusCode)
                                    {
                                        Dispatcher.Invoke(() => Output.Text = "Mecz zaakceptowany!");
                                    }
                                }
                            }
                        }
                        catch { /* Klient gry może być zajęty */ }
                    }
                    await Task.Delay(1000); // Sprawdzaj co sekundę
                }
            });
        }

        private async void AutoPickToggleButton_Click(object sender, RoutedEventArgs e)
        {
            var btn = sender as System.Windows.Controls.Primitives.ToggleButton;
            if (btn?.IsChecked != true) return;

            string pickId = "41"; // Potem podmienimy na ComboBox
            string banId = "77";

            await Task.Run(async () =>
            {
                while (true)
                {
                    bool stillEnabled = false;
                    List<int> pickIds = new List<int>();
                    List<int> banIds = new List<int>();

                    Dispatcher.Invoke(() => {
                        stillEnabled = AutoPickToggleButton.IsChecked ?? false;
                        // Pobieramy wszystkie ID z ListBoxów w kolejności
                        pickIds = PickPriorityList.Items.Cast<ChampionInfo>().Select(x => x.id).ToList();
                        banIds = BanPriorityList.Items.Cast<ChampionInfo>().Select(x => x.id).ToList();
                    });

                    if (!stillEnabled) break;

                    try
                    {
                        var res = await lcuClient.GetAsync($"https://127.0.0.1:{port}/lol-champ-select/v1/session");
                        if (res.IsSuccessStatusCode)
                        {
                            var session = JsonDocument.Parse(await res.Content.ReadAsStringAsync()).RootElement;
                            int myCellId = session.GetProperty("localPlayerCellId").GetInt32();
                            var actions = session.GetProperty("actions");

                            // Pobierz aktualne bany i picki z lobby (aby wiedzieć co jest zajęte)
                            var lockedIds = new HashSet<int>();

                            // Sprawdź bany
                            foreach (var actionGroup in actions.EnumerateArray())
                                foreach (var action in actionGroup.EnumerateArray())
                                    if (action.GetProperty("completed").GetBoolean())
                                        lockedIds.Add(action.GetProperty("championId").GetInt32());

                            // Sprawdź picki obu drużyn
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

                                        if (type == "ban" && isInProgress)
                                        {
                                            // BANOWANIE: Tylko gdy trwa (isInProgress)
                                            finalId = banIds.FirstOrDefault(id => !lockedIds.Contains(id));
                                            if (finalId > 0)
                                            {
                                                var body = new { championId = finalId, completed = true };
                                                var content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
                                                await lcuClient.PatchAsync($"https://127.0.0.1:{port}/lol-champ-select/v1/session/actions/{actId}", content);
                                            }
                                        }
                                        else if (type == "pick")
                                        {
                                            // PICKOWANIE (Intent + Właściwy Pick)
                                            finalId = pickIds.FirstOrDefault(id => !lockedIds.Contains(id));

                                            if (finalId > 0)
                                            {
                                                // KLUCZ: Jeśli trwa nasza kolej (isInProgress), dajemy completed: true (Lock In).
                                                // Jeśli to tylko faza intencji, dajemy completed: false (tylko podświetla).
                                                var body = new { championId = finalId, completed = isInProgress };
                                                var content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
                                                await lcuClient.PatchAsync($"https://127.0.0.1:{port}/lol-champ-select/v1/session/actions/{actId}", content);
                                            }
                                        }
                                    }
                                }
                            }
                        }
                    }
                    catch { /* Oczekiwanie */ }
                    await Task.Delay(500);
                }
            });


        }
        private void AddPick_Click(object sender, RoutedEventArgs e)
        {
            if (AllChampsCombo.SelectedItem is ChampionInfo champ && !PickPriorityList.Items.Contains(champ))
                PickPriorityList.Items.Add(champ);
        }

        private void AddBan_Click(object sender, RoutedEventArgs e)
        {
            if (AllChampsCombo.SelectedItem is ChampionInfo champ && !BanPriorityList.Items.Contains(champ))
                BanPriorityList.Items.Add(champ);
        }

        private void RemovePick_Click(object sender, RoutedEventArgs e) => PickPriorityList.Items.Remove(PickPriorityList.SelectedItem);
        private void RemoveBan_Click(object sender, RoutedEventArgs e) => BanPriorityList.Items.Remove(BanPriorityList.SelectedItem);


        // WYŚWIETLANIE PORTRETU
        private List<ChampionInfo> sortedAll; // Pole klasy na górze
        private async void SetChampImageFromLCU(int champId)
        {
            try
            {
                // Link do ikonki prosto z Twojego działającego klienta gry
                string url = $"https://127.0.0.1:{port}/lol-game-data/assets/v1/champion-icons/{champId}.png";

                using (var request = new HttpRequestMessage(HttpMethod.Get, url))
                {
                    // Dodajemy token (ten sam co w lcuClient)
                    var auth = Convert.ToBase64String(Encoding.ASCII.GetBytes($"riot:{token}"));
                    request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Basic", auth);

                    var response = await lcuClient.SendAsync(request);
                    if (response.IsSuccessStatusCode)
                    {
                        var stream = await response.Content.ReadAsStreamAsync();
                        var bitmap = new BitmapImage();
                        bitmap.BeginInit();
                        bitmap.StreamSource = stream;
                        bitmap.CacheOption = BitmapCacheOption.OnLoad;
                        bitmap.EndInit();

                        SelectedChampImage.Source = bitmap;
                    }
                }
            }
            catch { SelectedChampImage.Source = null; }
        }

        private void RuneChampCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (RuneChampCombo.SelectedValue is int champId)
            {
                SetChampImageFromLCU(champId);
            }
        }
        private void SaveRunePreset_Click(object sender, RoutedEventArgs e)
        {
            // Tutaj dodamy logikę zapisu Twojego wyboru run do pliku JSON
            MessageBox.Show("Zapisywanie run w przygotowaniu...");
        }

    }
}
