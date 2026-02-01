using System;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Collections.Generic;
using System.Linq;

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
            public string name { get; set; }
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
                skinList = skinList.OrderBy(x => x.Name).ToList();
                SkinsList.ItemsSource = skinList;
                Output.Text += $"\n\nPosiadane skiny: {skinList.Count}";
                // suma RP wszystkich skinów
                int totalRp = skinList.Sum(x => x.RpPrice);
                Output.Text += $"\nŁączna wartość RP skinów: {totalRp}";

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
                            bool isOwned = champ.GetProperty("ownership").GetProperty("owned").GetBoolean();

                            // ID 0 lub ujemne to zazwyczaj błędy/puste sloty
                            if (id > 0)
                            {
                                allChampsList.Add(new ChampionInfo { id = id, name = name });
                            }
                        }

                        var sortedChamps = allChampsList.OrderBy(c => c.name).ToList();

                        // 3. Przypisujemy do ComboBoxów
                        PickCombo.ItemsSource = sortedChamps;
                        BanCombo.ItemsSource = sortedChamps;

                        PickCombo.SelectedIndex = 0;
                        BanCombo.SelectedIndex = 0;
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

                                // Jeśli status to "InProgress", akceptujemy
                                if (doc.RootElement.GetProperty("playerResponse").GetString() == "None")
                                {
                                    await lcuClient.PostAsync($"https://127.0.0.1:{port}/lol-matchmaking/v1/ready-check/accept", null);
                                    Dispatcher.Invoke(() => Output.Text = "Mecz zaakceptowany!");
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
                    int pId = 0, bId = 0;

                    // Pobieramy aktualnie wybrane ID z ComboBoxów
                    Dispatcher.Invoke(() => {
                        stillEnabled = AutoPickToggleButton.IsChecked ?? false;
                        // (int) przekonwertuje SelectedValue na numer ID przypisany w XAML
                        pId = (int)(PickCombo.SelectedValue ?? 0);
                        bId = (int)(BanCombo.SelectedValue ?? 0);
                    });

                    if (!stillEnabled) break;
                    if (lcuClient == null) { await Task.Delay(2000); continue; }

                    try
                    {
                        var res = await lcuClient.GetAsync($"https://127.0.0.1:{port}/lol-champ-select/v1/session");
                        if (res.IsSuccessStatusCode)
                        {
                            var session = JsonDocument.Parse(await res.Content.ReadAsStringAsync()).RootElement;
                            int myCellId = session.GetProperty("localPlayerCellId").GetInt32();
                            var actions = session.GetProperty("actions");

                            foreach (var group in actions.EnumerateArray())
                            {
                                foreach (var act in group.EnumerateArray())
                                {
                                    int actorCellId = act.GetProperty("actorCellId").GetInt32();
                                    bool completed = act.GetProperty("completed").GetBoolean();
                                    string type = act.GetProperty("type").GetString();
                                    int actId = act.GetProperty("id").GetInt32();
                                    bool isInProgress = act.GetProperty("isInProgress").GetBoolean();

                                    if (actorCellId == myCellId && !completed)
                                    {
                                        // 1. Obsługa BANOWANIA (tylko gdy faza banów jest aktywna)
                                        if (type == "ban" && isInProgress)
                                        {
                                            var body = new { championId = bId, completed = true };
                                            var content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
                                            await lcuClient.PatchAsync($"https://127.0.0.1:{port}/lol-champ-select/v1/session/actions/{actId}", content);
                                        }

                                        // 2. Obsługa PICKOWANIA (Intent ORAZ właściwy Pick)
                                        if (type == "pick")
                                        {
                                            // Jeśli to faza INTENT (isInProgress jest zazwyczaj false dla picka podczas banów, 
                                            // ale akcja jest dostępna do edycji) LUB właściwy PICK (isInProgress == true)

                                            var body = new { championId = pId, completed = isInProgress };
                                            // Wyjaśnienie: 
                                            // completed = false podczas Intent (tylko podświetla)
                                            // completed = true podczas właściwego Picku (zatwierdza "Lock In")

                                            var content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
                                            await lcuClient.PatchAsync($"https://127.0.0.1:{port}/lol-champ-select/v1/session/actions/{actId}", content);

                                            if (isInProgress)
                                            {
                                                Dispatcher.Invoke(() => Output.Text = "Postać zatwierdzona (Lock-in)!");
                                            }
                                        }
                                    }
                                }
                            }
                        }
                    }
                    catch { /* Oczekiwanie na lobby */ }
                    await Task.Delay(500);
                }
            });

        }

    }
}
