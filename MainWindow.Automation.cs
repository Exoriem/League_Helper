using System.Diagnostics;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;

namespace LolWpfApp;

/// <summary>Jedna pętla: pilnuje połączenia z klientem i wykonuje włączone automaty.</summary>
public partial class MainWindow
{
    private const int MaxAttempts = 3;

    // Pamięć bieżącego champ selecta (czyszczona, gdy sesja znika)
    private int _declaredActionId = -1;
    private readonly Dictionary<(int ActionId, int ChampionId), int> _failedLocks = [];
    private int _runesDoneFor, _runeAttempts;
    private int _skinDoneFor, _skinAttempts;

    private async Task MonitorAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                if (_lcu.IsConnected && _lcu.IsStale()) OnDisconnected();

                if (!_lcu.IsConnected)
                {
                    if (!await _lcu.TryConnectAsync(ct))
                    {
                        await Task.Delay(2000, ct);
                        continue;
                    }
                    SetConnected(true);
                    _ = LoadGameDataAsync();
                }

                await UpdatePhaseAsync(ct);
                if (AutoAcceptToggle.IsChecked == true) await AcceptMatchAsync(ct);
                await HandleChampSelectAsync(ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
            catch (HttpRequestException ex) when (ex.StatusCode == null) { OnDisconnected(); } // brak połączenia
            catch (Exception ex) { Debug.WriteLine($"Monitor: {ex}"); } // klient zajęty - próbujemy dalej

            try { await Task.Delay(500, ct); }
            catch (OperationCanceledException) { return; }
        }
    }

    private void OnDisconnected()
    {
        _lcu.Disconnect();
        ResetChampSelect();
        SetConnected(false);
    }

    // ===== Auto accept =====

    private async Task AcceptMatchAsync(CancellationToken ct)
    {
        using var doc = await _lcu.GetJsonAsync("/lol-matchmaking/v1/ready-check", ct);
        if (doc == null) return;

        var root = doc.RootElement;
        if (root.GetProperty("state").GetString() != "InProgress" ||
            root.GetProperty("playerResponse").GetString() != "None") return;

        if (!await _lcu.SendAsync(HttpMethod.Post, "/lol-matchmaking/v1/ready-check/accept", ct: ct)) return;
        SetActivity("Match accepted");
        if (MinimizeAfterAcceptCheck.IsChecked == true) MinimizeLeagueClient();
    }

    // ===== Champ select =====

    private async Task HandleChampSelectAsync(CancellationToken ct)
    {
        bool draft = AutoDraftToggle.IsChecked == true;
        bool runes = AutoRunesToggle.IsChecked == true;
        bool skin = AutoSkinToggle.IsChecked == true;
        if (!draft && !runes && !skin)
        {
            ResetChampSelect();
            return;
        }

        using var doc = await _lcu.GetJsonAsync("/lol-champ-select/v1/session", ct);
        if (doc == null)
        {
            ResetChampSelect();
            return;
        }
        if (ChampSelectState.Parse(doc.RootElement) is not { } state) return;

        if (draft) await HandleDraftAsync(state, ct);
        if (state.IsLocked && state.ChampionId > 0)
        {
            if (runes) await HandleRunesAsync(state.ChampionId, ct);
            if (skin) await HandleSkinAsync(state.ChampionId, ct);
        }
    }

    private void ResetChampSelect()
    {
        _declaredActionId = -1;
        _failedLocks.Clear();
        _runesDoneFor = _runeAttempts = 0;
        _skinDoneFor = _skinAttempts = 0;
    }

    private void AutoRunesToggle_Checked(object sender, RoutedEventArgs e) => _runesDoneFor = _runeAttempts = 0;
    private void AutoSkinToggle_Checked(object sender, RoutedEventArgs e) => _skinDoneFor = _skinAttempts = 0;

    private async Task HandleDraftAsync(ChampSelectState state, CancellationToken ct)
    {
        var role = _roles.First(r => r.Key == state.RoleKey);
        foreach (var action in state.PendingActions)
        {
            if (action.Type == "pick" && state.Phase == "PLANNING")
            {
                // Deklarację wysyłamy raz, żeby nie nadpisywać ręcznej zmiany gracza
                if (action.Id == _declaredActionId) continue;
                var intent = role.Picks.FirstOrDefault(c => !state.Unavailable.Contains(c.Id));
                if (intent != null && await SendActionAsync(action.Id, intent.Id, completed: false, ct))
                    _declaredActionId = action.Id;
            }
            else if (action.IsInProgress && state.Phase == "BAN_PICK" && action.Type is "ban" or "pick")
            {
                await LockAsync(state, role, action, ct);
            }
        }
    }

    private async Task LockAsync(ChampSelectState state, RoleLists role, DraftAction action, CancellationToken ct)
    {
        bool isBan = action.Type == "ban";
        var candidates = (isBan ? role.Bans : role.Picks)
            .Where(c => !state.Unavailable.Contains(c.Id) && !(isBan && state.TeamIntents.Contains(c.Id)))
            .ToList();
        if (candidates.Count == 0)
        {
            SetActivity($"No available champion on the {role.Title} {action.Type} list", isError: true);
            return;
        }

        // Champion odrzucony kilka razy (np. nieposiadany) ustępuje kolejnemu z listy
        int Failures(ChampionInfo c) => _failedLocks.GetValueOrDefault((action.Id, c.Id));
        var choice = candidates.FirstOrDefault(c => Failures(c) < MaxAttempts);
        if (choice == null)
        {
            _failedLocks.Clear();
            choice = candidates[0];
        }

        if (!await SendActionAsync(action.Id, choice.Id, completed: true, ct))
        {
            _failedLocks[(action.Id, choice.Id)] = Failures(choice) + 1;
            SetActivity($"Client rejected {action.Type}: {choice.Name}", isError: true);
            return;
        }

        SetActivity($"{(isBan ? "Banned" : "Picked")} {choice.Name}");
        if (MinimizeDuringLobbyCheck.IsChecked == true) MinimizeLeagueClient();
    }

    private Task<bool> SendActionAsync(int actionId, int championId, bool completed, CancellationToken ct) =>
        _lcu.SendAsync(HttpMethod.Patch, $"/lol-champ-select/v1/session/actions/{actionId}", new { championId, completed }, ct);

    // ===== Auto runy i czary =====

    private async Task HandleRunesAsync(int championId, CancellationToken ct)
    {
        if (championId == _runesDoneFor) return;

        string name = GetChampion(championId).Name;
        var preset = _presets.FirstOrDefault(p => p.ChampionId == championId);
        if (preset == null)
        {
            _runesDoneFor = championId;
            SetActivity($"No saved runes for {name}", isError: true);
            return;
        }

        _runeAttempts++;
        bool spells = await _lcu.SendAsync(HttpMethod.Patch, "/lol-champ-select/v1/session/my-selection",
            new { spell1Id = preset.SpellD, spell2Id = preset.SpellF }, ct);
        bool runes = await ApplyRunePageAsync(preset, name, ct);

        if (spells && runes) SetActivity($"Runes and spells set for {name}");
        else SetActivity($"Could not set {(runes ? "spells" : "runes")} for {name}", isError: true);

        if ((spells && runes) || _runeAttempts >= MaxAttempts)
        {
            _runesDoneFor = championId;
            _runeAttempts = 0;
        }
    }

    private async Task<bool> ApplyRunePageAsync(ChampionRunes preset, string championName, CancellationToken ct)
    {
        var page = new
        {
            name = "RUNES: " + championName,
            primaryStyleId = preset.PrimaryStyleId,
            subStyleId = preset.SubStyleId,
            selectedPerkIds = preset.SelectedPerks,
            current = true,
        };

        // 1. Nadpisz bieżącą stronę, jeśli nie jest stroną Riotu
        using (var current = await _lcu.GetJsonAsync("/lol-perks/v1/currentpage", ct))
        {
            if (current != null && EditablePageId(current.RootElement) is { } id && await PutPage(id)) return true;
        }

        // 2. Utwórz nową
        if (await _lcu.SendAsync(HttpMethod.Post, "/lol-perks/v1/pages", page, ct)) return true;

        // 3. Brak wolnych miejsc - nadpisz dowolną edytowalną, najchętniej utworzoną przez nas
        using var pages = await _lcu.GetJsonAsync("/lol-perks/v1/pages", ct);
        if (pages == null) return false;
        var target = pages.RootElement.EnumerateArray()
            .Where(p => EditablePageId(p) != null)
            .OrderByDescending(p => p.GetProperty("name").GetString()?.StartsWith("RUNES: ") == true)
            .Select(EditablePageId)
            .FirstOrDefault();
        return target is { } pageId && await PutPage(pageId);

        Task<bool> PutPage(int id) => _lcu.SendAsync(HttpMethod.Put, $"/lol-perks/v1/pages/{id}", page, ct);

        static int? EditablePageId(JsonElement p) =>
            p.TryGetProperty("isEditable", out var editable) && editable.ValueKind == JsonValueKind.True
                ? p.GetProperty("id").GetInt32()
                : null;
    }

    // ===== Auto skin =====

    private async Task HandleSkinAsync(int championId, CancellationToken ct)
    {
        if (championId == _skinDoneFor) return;

        await Task.Delay(500, ct); // klient potrzebuje chwili po zatwierdzeniu championa
        _skinAttempts++;
        bool done = await ApplySkinAsync(championId, ct);
        if (done) SetActivity($"Skin set for {GetChampion(championId).Name}");
        if (done || _skinAttempts >= MaxAttempts)
        {
            _skinDoneFor = championId;
            _skinAttempts = 0;
        }
    }

    private async Task<bool> ApplySkinAsync(int championId, CancellationToken ct)
    {
        using var doc = await _lcu.GetJsonAsync(
            $"/lol-champions/v1/inventories/{_lcu.SummonerId}/champions/{championId}/skins", ct);
        if (doc == null) return false;

        var owned = doc.RootElement.EnumerateArray()
            .Where(s => s.GetProperty("ownership").GetProperty("owned").GetBoolean())
            .Select(s => s.GetProperty("id").GetInt32())
            .OrderDescending() // wyższe id = nowszy skin
            .ToList();
        if (owned.Count == 0) return false;

        int skinId = (SkinModeCombo.SelectedValue as string) switch
        {
            "Random" => owned[Random.Shared.Next(owned.Count)],
            "Newest" => owned[0],
            // Rzadkość bierzemy z katalogu skinów; przy remisie wygrywa nowszy
            _ => owned.OrderByDescending(id => Rarities.Rank(_skinRarity.GetValueOrDefault(id, Rarities.Unknown))).First(),
        };
        return await _lcu.SendAsync(HttpMethod.Patch, "/lol-champ-select/v1/session/my-selection",
            new { selectedSkinId = skinId }, ct);
    }

    // ===== Status =====

    private async Task UpdatePhaseAsync(CancellationToken ct)
    {
        using var doc = await _lcu.GetJsonAsync("/lol-gameflow/v1/gameflow-phase", ct);
        PhaseText.Text = doc?.RootElement.GetString() switch
        {
            "Lobby" => "In lobby",
            "Matchmaking" => "Searching for a match",
            "ReadyCheck" => "Match found",
            "ChampSelect" => "Champion select",
            "GameStart" or "InProgress" or "Reconnect" => "In game",
            "WaitingForStats" or "PreEndOfGame" or "EndOfGame" => "Post-game",
            _ => "Connected",
        };
    }

    private void SetConnected(bool connected)
    {
        StatusDot.Fill = (Brush)FindResource(connected ? "OnBrush" : "MutedBrush");
        PlayerText.Text = connected ? _lcu.PlayerName : "League client not running";
        PhaseText.Text = connected ? "Connected" : "Waiting for the client…";
        UpdateRuneEditorState();
    }

    private void SetActivity(string message, bool isError = false)
    {
        ActivityPanel.Visibility = Visibility.Visible;
        ActivityText.Text = message;
        ActivityText.Foreground = (Brush)FindResource(isError ? "DangerTextBrush" : "TextBrush");
        ActivityTime.Text = DateTime.Now.ToString("HH:mm:ss");
    }

    // ===== Minimalizowanie klienta =====

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    private static void MinimizeLeagueClient()
    {
        const int SW_MINIMIZE = 6;
        foreach (var process in Process.GetProcessesByName("LeagueClientUx"))
        {
            using (process)
            {
                if (process.MainWindowHandle != IntPtr.Zero) ShowWindow(process.MainWindowHandle, SW_MINIMIZE);
            }
        }
    }
}
