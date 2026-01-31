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
        public int RpPrice { get; set; }
    }

    public partial class MainWindow : Window
    {
        private bool nameSortAscending = true;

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

                // mapa itemId -> pełny SkinItem
                var skinInfoMap = new Dictionary<int, SkinItem>();

                foreach (var skin in skinsDb.EnumerateObject())
                {
                    var s = skin.Value;

                    if (!s.TryGetProperty("id", out var idProp) ||
                        !s.TryGetProperty("name", out var nameProp))
                        continue;

                    int id = idProp.GetInt32();
                    string name = nameProp.GetString();
                    string rarity = "Unknown";
                    if (s.TryGetProperty("rarity", out var r))
                    {
                        var raw = r.GetString();       // np. "kLegendary"
                        if (!string.IsNullOrEmpty(raw) && raw.Length > 1 && raw[0] == 'k')
                            rarity = raw.Substring(1); // usuwa "k"
                        else
                            rarity = raw;
                    }
                    int rpPrice = 0;

                    if (s.TryGetProperty("price", out var priceProp) && priceProp.TryGetProperty("rp", out var rp))
                        rpPrice = rp.GetInt32();

                    skinInfoMap[id] = new SkinItem
                    {
                        Name = name,
                        Rarity = rarity,
                        RpPrice = rpPrice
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

                // Sortowanie domyślnie po nazwie
                skinList = skinList.OrderBy(x => x.Name).ToList();

                SkinsList.ItemsSource = skinList;
                Output.Text += $"\n\nPosiadane skiny: {skinList.Count}";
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
                        list = list.OrderBy(x => x.Rarity).ToList();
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
