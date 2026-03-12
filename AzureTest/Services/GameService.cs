using AzureTest.Models;

namespace AzureTest.Services;

public class GameService : IGameService
{
    private readonly object _lock = new();
    private readonly Quiz _quiz;
    private GameState _state = new();

    public GameService()
    {
        _quiz = BuildQuiz();
    }

    public GameState GetState()
    {
        lock (_lock) return _state;
    }

    public Quiz GetQuiz() => _quiz;

    public List<PlayerInfo> GetPlayers()
    {
        lock (_lock) return [.. _state.Players];
    }

    public PlayerInfo AddPlayer(string playerName)
    {
        lock (_lock)
        {
            if (_state.Phase != GamePhase.Lobby)
                throw new InvalidOperationException("Cannot join: game already started.");

            if (_state.Players.Any(p => p.Name.Equals(playerName, StringComparison.OrdinalIgnoreCase)))
                throw new InvalidOperationException($"Player '{playerName}' already joined.");

            var player = new PlayerInfo { Name = playerName };
            _state.Players.Add(player);
            _state.AllAnswers[playerName] = [];
            return player;
        }
    }

    public void StartGame()
    {
        lock (_lock)
        {
            if (_state.Phase != GamePhase.Lobby)
                throw new InvalidOperationException("Game already started.");
            if (_state.Players.Count == 0)
                throw new InvalidOperationException("No players have joined.");

            _state.Phase = GamePhase.InProgress;
        }
    }

    public Question? GetCurrentQuestion()
    {
        lock (_lock)
        {
            if (_state.CurrentQuestionIndex < 0 || _state.CurrentQuestionIndex >= _quiz.Questions.Count)
                return null;
            return _quiz.Questions[_state.CurrentQuestionIndex];
        }
    }

    public Question? AdvanceToNextQuestion()
    {
        lock (_lock)
        {
            _state.CurrentQuestionIndex++;
            _state.CurrentAnswers.Clear();

            if (_state.CurrentQuestionIndex >= _quiz.Questions.Count)
                return null;

            return _quiz.Questions[_state.CurrentQuestionIndex];
        }
    }

    public bool RecordAnswer(string playerName, int questionIndex, int answerIndex)
    {
        lock (_lock)
        {
            if (_state.Phase != GamePhase.InProgress)
                return false;
            if (questionIndex != _state.CurrentQuestionIndex)
                return false;
            if (_state.CurrentAnswers.ContainsKey(playerName))
                return false;

            _state.CurrentAnswers[playerName] = answerIndex;

            if (_state.AllAnswers.TryGetValue(playerName, out var answers))
            {
                while (answers.Count <= questionIndex)
                    answers.Add(-1);
                answers[questionIndex] = answerIndex;
            }

            return true;
        }
    }

    public bool HaveAllPlayersAnswered()
    {
        lock (_lock)
        {
            return _state.CurrentAnswers.Count >= _state.Players.Count;
        }
    }

    public void EndGame()
    {
        lock (_lock)
        {
            _state.Phase = GamePhase.Finished;
        }
    }

    public void Reset()
    {
        lock (_lock)
        {
            _state = new GameState();
        }
    }

    private static Quiz BuildQuiz() => new()
    {
        Title = "General Knowledge Quiz",
        Questions =
        [
            new() { Index = 0, Text = "What is the capital of France?", Answers = ["Berlin", "Madrid", "Paris", "Rome"], CorrectAnswerIndex = 2 },
            new() { Index = 1, Text = "Which planet is known as the Red Planet?", Answers = ["Venus", "Mars", "Jupiter", "Saturn"], CorrectAnswerIndex = 1 },
            new() { Index = 2, Text = "What is the largest ocean on Earth?", Answers = ["Atlantic", "Indian", "Arctic", "Pacific"], CorrectAnswerIndex = 3 },
            new() { Index = 3, Text = "Who wrote 'Romeo and Juliet'?", Answers = ["Dickens", "Shakespeare", "Austen", "Hemingway"], CorrectAnswerIndex = 1 },
            new() { Index = 4, Text = "What is the chemical symbol for gold?", Answers = ["Go", "Gd", "Au", "Ag"], CorrectAnswerIndex = 2 },
            new() { Index = 5, Text = "How many continents are there?", Answers = ["5", "6", "7", "8"], CorrectAnswerIndex = 2 },
            new() { Index = 6, Text = "What year did the Titanic sink?", Answers = ["1905", "1912", "1920", "1898"], CorrectAnswerIndex = 1 },
            new() { Index = 7, Text = "Which element has the atomic number 1?", Answers = ["Helium", "Oxygen", "Carbon", "Hydrogen"], CorrectAnswerIndex = 3 },
            new() { Index = 8, Text = "What is the speed of light (approx)?", Answers = ["300,000 km/s", "150,000 km/s", "500,000 km/s", "1,000,000 km/s"], CorrectAnswerIndex = 0 },
            new() { Index = 9, Text = "Which language has the most native speakers?", Answers = ["English", "Spanish", "Hindi", "Mandarin Chinese"], CorrectAnswerIndex = 3 },
        ]
    };
}
