using System;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Collections.Generic;

namespace LolWpfApp
{
    public partial class MainWindow : Window
    {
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

                // ===== CDRAGON CLIENT (NORMALNY) =====
                var httpClient = new HttpClient();

                var skinsData = await httpClient.GetStringAsync(
                    "https://raw.communitydragon.org/latest/plugins/rcp-be-lol-game-data/global/default/v1/skins.json");

                var skinsDb = JsonDocument.Parse(skinsData).RootElement;

                var skinMap = new Dictionary<int, string>();

                foreach (var skin in skinsDb.EnumerateObject())
                {
                    if (skin.Value.TryGetProperty("id", out var idProp) &&
                        skin.Value.TryGetProperty("name", out var nameProp))
                    {
                        skinMap[idProp.GetInt32()] = nameProp.GetString();
                    }
                }

                // ===== TWOJE SKINY =====
                var ownedSkinsResponse = await lcuClient.GetStringAsync(
                    $"https://127.0.0.1:{port}/lol-inventory/v2/inventory/CHAMPION_SKIN");

                var ownedSkins = JsonDocument.Parse(ownedSkinsResponse).RootElement;

                var list = new List<string>();

                foreach (var s in ownedSkins.EnumerateArray())
                {
                    var itemId = s.GetProperty("itemId").GetInt32();

                    if (skinMap.TryGetValue(itemId, out var skinName))
                    {
                        list.Add(skinName);
                    }
                }

                SkinsList.ItemsSource = list;
            }
            catch (Exception ex)
            {
                Output.Text = ex.ToString();
            }
        }
    }
}
