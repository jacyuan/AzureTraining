namespace AzureTest.Models;

public enum GamePhase
{
    Lobby,
    InProgress,
    Finished
}

public class GameState
{
    public GamePhase Phase { get; set; } = GamePhase.Lobby;
    public List<PlayerInfo> Players { get; set; } = [];
    public int CurrentQuestionIndex { get; set; } = -1;
    public Dictionary<string, int> CurrentAnswers { get; set; } = [];
    public Dictionary<string, List<int>> AllAnswers { get; set; } = [];
}
