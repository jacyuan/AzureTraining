using AzureTest.Models;

namespace AzureTest.Services;

public interface IGameService
{
    GameState GetState();
    Quiz GetQuiz();
    List<PlayerInfo> GetPlayers();
    PlayerInfo AddPlayer(string playerName);
    void StartGame();
    Question? GetCurrentQuestion();
    Question? AdvanceToNextQuestion();
    bool RecordAnswer(string playerName, int questionIndex, int answerIndex);
    bool HaveAllPlayersAnswered();
    void EndGame();
    void Reset();
}
