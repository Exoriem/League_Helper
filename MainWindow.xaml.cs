using System;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Windows;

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

                var handler = new HttpClientHandler();
                handler.ServerCertificateCustomValidationCallback =
                    HttpClientHandler.DangerousAcceptAnyServerCertificateValidator;

                var client = new HttpClient(handler);

                var auth = Convert.ToBase64String(Encoding.ASCII.GetBytes($"riot:{token}"));
                client.DefaultRequestHeaders.Authorization =
                    new System.Net.Http.Headers.AuthenticationHeaderValue("Basic", auth);

                var response = await client.GetStringAsync($"https://127.0.0.1:{port}/lol-summoner/v1/current-summoner");

                using var json = JsonDocument.Parse(response);
                var gameName = json.RootElement.GetProperty("gameName").GetString();
                var tagLine = json.RootElement.GetProperty("tagLine").GetString();

                Output.Text = $"Nick: {gameName}#{tagLine}";

            }
            catch (Exception ex)
            {
                Output.Text = ex.ToString();
            }
        }
    }
}
