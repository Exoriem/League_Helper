using System.Text.Json;

namespace LolWpfApp;

public record DraftAction(int Id, string Type, bool IsInProgress);

/// <summary>Stan wyboru postaci wyciągnięty z /lol-champ-select/v1/session.</summary>
public class ChampSelectState
{
    public string Phase { get; private init; } = "";
    public string RoleKey { get; private init; } = "MID";
    public int ChampionId { get; private init; }
    public bool IsLocked { get; private init; }

    /// <summary>Nasze niezakończone akcje (ban/pick).</summary>
    public List<DraftAction> PendingActions { get; } = [];

    /// <summary>Championi zbanowani albo wybrani przez innych.</summary>
    public HashSet<int> Unavailable { get; } = [];

    /// <summary>Championi, których chcemy grać my lub sojusznicy - tych nie banujemy.</summary>
    public HashSet<int> TeamIntents { get; } = [];

    public static ChampSelectState? Parse(JsonElement session)
    {
        int myCell = Int(session, "localPlayerCellId", -1);
        var team = Items(session, "myTeam").ToList();
        var me = team.FirstOrDefault(p => Int(p, "cellId", -2) == myCell);
        if (me.ValueKind != JsonValueKind.Object) return null; // np. tryb obserwatora

        var actions = Items(session, "actions")
            .Where(group => group.ValueKind == JsonValueKind.Array)
            .SelectMany(group => group.EnumerateArray())
            .ToList();
        bool IsMine(JsonElement a) => Int(a, "actorCellId", -2) == myCell;

        var state = new ChampSelectState
        {
            Phase = session.TryGetProperty("timer", out var timer) ? Str(timer, "phase") : "",
            RoleKey = Str(me, "assignedPosition").ToUpperInvariant() switch
            {
                "TOP" => "TOP",
                "JUNGLE" => "JNG",
                "MIDDLE" => "MID",
                "BOTTOM" => "BOT",
                "UTILITY" => "SUP",
                _ => "MID", // tryby bez przypisanej roli
            },
            ChampionId = Int(me, "championId"),
            IsLocked = actions.Any(a => IsMine(a) && Str(a, "type") == "pick" && Bool(a, "completed")),
        };

        foreach (var action in actions)
        {
            if (Bool(action, "completed"))
                state.Unavailable.Add(Int(action, "championId"));
            else if (IsMine(action))
                state.PendingActions.Add(new DraftAction(Int(action, "id"), Str(action, "type"), Bool(action, "isInProgress")));
        }

        foreach (var player in team)
        {
            // Własny, tylko podświetlony champion NIE jest zajęty - inaczej pominęlibyśmy pierwszy wybór z listy
            if (Int(player, "cellId", -2) != myCell) state.Unavailable.Add(Int(player, "championId"));
            state.TeamIntents.Add(Int(player, "championId"));
            state.TeamIntents.Add(Int(player, "championPickIntent"));
        }
        foreach (var player in Items(session, "theirTeam"))
            state.Unavailable.Add(Int(player, "championId"));

        return state;
    }

    private static IEnumerable<JsonElement> Items(JsonElement e, string name) =>
        e.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.Array ? p.EnumerateArray() : [];

    private static int Int(JsonElement e, string name, int fallback = 0) =>
        e.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.Number && p.TryGetInt32(out int v) ? v : fallback;

    private static bool Bool(JsonElement e, string name) =>
        e.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.True;

    private static string Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString()! : "";
}
