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
        private bool nameSortAscending = true;
        private bool raritySortAscending = false;

        // hierarchia rarity do sortowania
        private readonly Dictionary<string, int> rarityRank = new Dictionary<string, int>
        {
            { "Transcendent", 7 },
            { "Exalted", 6 },
            { "Ultimate", 5 },
            { "Mythic", 4 },
            { "Legendary", 3 },
            { "Epic", 2 },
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
                var port = parts[2];
                var token = parts[3];

                // ===== LCU CLIENT =====
                var handler = new HttpClientHandler();
                handler.ServerCertificateCustomValidationCallback =
                    HttpClientHandler.DangerousAcceptAnyServerCertificateValidator;

                var lcuClient = new HttpClient(handler);

                var auth = Convert.ToBase64String(Encoding.ASCII.GetBytes($"riot:{token}"));
                lcuClient.DefaultRequestHeaders.Authorization =
                    new System.Net.Http.Headers.AuthenticationHeaderValue("Basic", auth);

                // ===== SUMMONER =====
                var response = await lcuClient.GetStringAsync(
                    $"https://127.0.0.1:{port}/lol-summoner/v1/current-summoner");

                using var json = JsonDocument.Parse(response);
                var gameName = json.RootElement.GetProperty("gameName").GetString();
                var tagLine = json.RootElement.GetProperty("tagLine").GetString();

                Output.Text = $"Nick: {gameName}#{tagLine}";

                // ===== CDRAGON CLIENT =====
                var httpClient = new HttpClient();

                var skinsData = await httpClient.GetStringAsync(
                    "https://raw.communitydragon.org/latest/plugins/rcp-be-lol-game-data/global/default/v1/skins.json");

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
                var ownedSkinsResponse = await lcuClient.GetStringAsync(
                    $"https://127.0.0.1:{port}/lol-inventory/v2/inventory/CHAMPION_SKIN");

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
    }
}
