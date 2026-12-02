using System.Text.Json;

namespace BPMusic;

internal enum GameStage
{
    Disconnected,
    Lobby,
    Queue,
    Ban,
    Pick,
    InGame,
    Results,
    Waiting
}

internal sealed record StageOption(GameStage Stage, string Label)
{
    public override string ToString() => Label;
}

internal static class GameStages
{
    private static readonly StageOption Ban = new(GameStage.Ban, "禁用");
    private static readonly StageOption Pick = new(GameStage.Pick, "选人");
    private static readonly StageOption Results = new(GameStage.Results, "结算");

    public static readonly StageOption[] Playlists =
    {
        new(GameStage.Lobby, "大厅 / 排队"),
        Ban,
        Pick,
        Results
    };

    public static readonly StageOption[] Demo =
    {
        new(GameStage.Lobby, "大厅"),
        new(GameStage.Queue, "排队"),
        Ban,
        Pick,
        new(GameStage.InGame, "对局中"),
        Results
    };

    public static string Label(GameStage stage) => stage switch
    {
        GameStage.Disconnected => "等待客户端",
        GameStage.Waiting => "客户端切换中",
        GameStage.Lobby => "大厅",
        GameStage.Queue => "排队",
        GameStage.InGame => "对局中",
        _ => PlaylistLabel(stage)
    };

    public static string PlaylistLabel(GameStage stage) => Playlists.First(playlist => playlist.Stage == stage).Label;

    public static GameStage FromPhase(string? phase) => phase switch
    {
        "None" or "Lobby" or "Tutorial" => GameStage.Lobby,
        "Matchmaking" or "ReadyCheck" => GameStage.Queue,
        "ChampSelect" => GameStage.Pick,
        "GameStart" or "InProgress" or "Reconnect" or "TerminatedInError" => GameStage.InGame,
        "WaitingForStats" or "PreEndOfGame" or "EndOfGame" => GameStage.Results,
        _ => GameStage.Waiting
    };

    public static GameStage FromChampionSelect(JsonElement session, GameStage previous)
    {
        if (session.ValueKind != JsonValueKind.Object)
            return GameStage.Pick;

        if (session.TryGetProperty("timer", out var timer)
            && timer.ValueKind == JsonValueKind.Object
            && timer.TryGetProperty("phase", out var phase)
            && phase.ValueKind == JsonValueKind.String)
        {
            switch (phase.GetString())
            {
                case "PLANNING":
                case "FINALIZATION":
                case "GAME_STARTING":
                    return GameStage.Pick;
                case "BANNING":
                    return GameStage.Ban;
                case "PICKING":
                    return GameStage.Pick;
            }
        }

        if (session.TryGetProperty("actions", out var rounds) && rounds.ValueKind == JsonValueKind.Array)
        {
            foreach (var round in rounds.EnumerateArray())
            {
                if (round.ValueKind != JsonValueKind.Array)
                    continue;

                foreach (var action in round.EnumerateArray())
                {
                    if (action.ValueKind != JsonValueKind.Object
                        || !action.TryGetProperty("isInProgress", out var active)
                        || active.ValueKind != JsonValueKind.True
                        || !action.TryGetProperty("type", out var type)
                        || type.ValueKind != JsonValueKind.String)
                        continue;

                    switch (type.GetString())
                    {
                        case "ban": return GameStage.Ban;
                        case "pick": return GameStage.Pick;
                    }
                }
            }
        }

        return previous == GameStage.Ban ? GameStage.Ban : GameStage.Pick;
    }
}
