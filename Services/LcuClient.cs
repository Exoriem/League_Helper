using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows.Media.Imaging;

namespace LolWpfApp;

/// <summary>Połączenie z lokalnym API klienta League of Legends (LCU).</summary>
public sealed class LcuClient
{
    private const string DefaultInstallDir = @"C:\Riot Games\League of Legends";

    private HttpClient? _http;
    private string? _lockfilePath;
    private string? _lockfileContent;
    private readonly Dictionary<string, BitmapImage> _imageCache = [];

    public bool IsConnected => _http != null;
    public string PlayerName { get; private set; } = "";
    public long SummonerId { get; private set; }

    /// <summary>Szuka lockfile i sprawdza, czy gracz jest zalogowany. False = spróbuj później.</summary>
    public async Task<bool> TryConnectAsync(CancellationToken ct)
    {
        Disconnect();

        var (path, content) = await Task.Run(FindLockfile, ct);
        if (path == null || content == null) return false;

        var parts = content.Split(':'); // nazwa:pid:port:hasło:protokół
        if (parts.Length < 5) return false;

        var http = new HttpClient(new HttpClientHandler
        {
            // Klient gry używa własnego certyfikatu; łączymy się wyłącznie z 127.0.0.1
            ServerCertificateCustomValidationCallback = HttpClientHandler.DangerousAcceptAnyServerCertificateValidator,
            UseProxy = false,
        })
        {
            BaseAddress = new Uri($"https://127.0.0.1:{parts[2]}"),
            Timeout = TimeSpan.FromSeconds(5),
        };
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Basic", Convert.ToBase64String(Encoding.ASCII.GetBytes($"riot:{parts[3]}")));

        try
        {
            using var summoner = JsonDocument.Parse(await http.GetStringAsync("/lol-summoner/v1/current-summoner", ct));
            var root = summoner.RootElement;
            SummonerId = root.GetProperty("summonerId").GetInt64();
            PlayerName = $"{root.GetProperty("gameName").GetString()}#{root.GetProperty("tagLine").GetString()}";
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            // Klient dopiero wstaje, gracz niezalogowany albo stary lockfile po awarii
            Debug.WriteLine($"Connect: {ex.Message}");
            http.Dispose();
            return false;
        }

        _lockfilePath = path;
        _lockfileContent = content;
        _http = http;
        return true;
    }

    public void Disconnect()
    {
        _http?.Dispose();
        _http = null;
    }

    /// <summary>True, gdy klient został zamknięty lub uruchomiony ponownie (nowy port i hasło).</summary>
    public bool IsStale() => _lockfilePath == null || ReadLockfile(_lockfilePath) != _lockfileContent;

    private HttpClient Http => _http ?? throw new HttpRequestException("League client is not connected.");

    public Task<HttpResponseMessage> GetAsync(string path, CancellationToken ct = default) => Http.GetAsync(path, ct);

    /// <summary>GET + parsowanie. Null, gdy endpoint zwrócił błąd HTTP (np. 404 = brak sesji).</summary>
    public async Task<JsonDocument?> GetJsonAsync(string path, CancellationToken ct = default)
    {
        using var response = await GetAsync(path, ct);
        if (!response.IsSuccessStatusCode) return null;
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
    }

    /// <summary>Wysyła żądanie z opcjonalnym JSON-em i zwraca, czy klient je przyjął.</summary>
    public async Task<bool> SendAsync(HttpMethod method, string path, object? body = null, CancellationToken ct = default)
    {
        using var request = new HttpRequestMessage(method, path);
        if (body != null)
            request.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
        using var response = await Http.SendAsync(request, ct);
        return response.IsSuccessStatusCode;
    }

    /// <summary>Obrazek z klienta gry albo null. Dużych grafik (splashy) nie warto trzymać w pamięci.</summary>
    public async Task<BitmapImage?> GetImageAsync(string path, bool cache = true)
    {
        if (path.Length == 0) return null;
        path = path.ToLowerInvariant();
        if (_imageCache.TryGetValue(path, out var cached)) return cached;
        try
        {
            using var response = await GetAsync(path);
            if (!response.IsSuccessStatusCode) return null;

            var image = new BitmapImage();
            image.BeginInit();
            image.StreamSource = new MemoryStream(await response.Content.ReadAsByteArrayAsync());
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.EndInit();
            image.Freeze();
            if (cache) _imageCache[path] = image;
            return image;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Image {path}: {ex.Message}");
            return null;
        }
    }

    // ===== Szukanie lockfile =====

    private static (string? Path, string? Content) FindLockfile()
    {
        foreach (var dir in InstallDirCandidates().Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var path = Path.Combine(dir, "lockfile");
            var content = ReadLockfile(path);
            if (!string.IsNullOrWhiteSpace(content)) return (path, content);
        }
        return (null, null);
    }

    private static IEnumerable<string> InstallDirCandidates()
    {
        // 1. Uruchomiony proces klienta - działa przy każdej lokalizacji instalacji
        foreach (var name in new[] { "LeagueClientUx", "LeagueClient" })
        {
            foreach (var process in Process.GetProcessesByName(name))
            {
                string? dir = null;
                using (process)
                {
                    try { dir = Path.GetDirectoryName(process.MainModule?.FileName); }
                    catch { /* brak uprawnień do procesu - próbujemy kolejnych sposobów */ }
                }
                if (dir != null) yield return dir;
            }
        }

        // 2. Ścieżka zapisana przez instalator Riot
        if (ReadInstallDirFromRiotMetadata() is { } installed) yield return installed;

        // 3. Domyślna lokalizacja na każdym dysku
        yield return DefaultInstallDir;
        foreach (var drive in Environment.GetLogicalDrives())
            yield return Path.Combine(drive, "Riot Games", "League of Legends");
    }

    private static string? ReadInstallDirFromRiotMetadata()
    {
        try
        {
            var file = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                @"Riot Games\Metadata\league_of_legends.live\league_of_legends.live.product_settings.yaml");
            if (!File.Exists(file)) return null;
            var match = Regex.Match(File.ReadAllText(file), "product_install_full_path:\\s*\"?([^\"\\r\\n]+)");
            return match.Success ? match.Groups[1].Value.Trim() : null;
        }
        catch { return null; }
    }

    private static string? ReadLockfile(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            // Klient trzyma ten plik otwarty, stąd FileShare
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd();
        }
        catch { return null; }
    }
}
