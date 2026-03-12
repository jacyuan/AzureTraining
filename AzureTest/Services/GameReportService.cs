using System.Net.Http.Json;
using AzureTest.Models;

namespace AzureTest.Services;

public class GameReportService : IGameReportService
{
    private readonly IGameService _gameService;
    private readonly HttpClient _httpClient;
    private readonly IConfiguration _configuration;
    private readonly ILogger<GameReportService> _logger;

    public GameReportService(
        IGameService gameService,
        HttpClient httpClient,
        IConfiguration configuration,
        ILogger<GameReportService> logger)
    {
        _gameService = gameService;
        _httpClient = httpClient;
        _configuration = configuration;
        _logger = logger;
    }

    public GameReport BuildReport()
    {
        var quiz = _gameService.GetQuiz();
        var state = _gameService.GetState();

        var report = new GameReport
        {
            QuizTitle = quiz.Title,
            PlayedAt = DateTimeOffset.UtcNow,
            TotalQuestions = quiz.Questions.Count
        };

        foreach (var (playerName, answers) in state.AllAnswers)
        {
            var playerResult = new PlayerResult { PlayerName = playerName };

            for (var i = 0; i < quiz.Questions.Count; i++)
            {
                var question = quiz.Questions[i];
                var selectedIndex = i < answers.Count ? answers[i] : -1;

                playerResult.Answers.Add(new PlayerAnswer
                {
                    QuestionIndex = i,
                    QuestionText = question.Text,
                    SelectedAnswerIndex = selectedIndex,
                    SelectedAnswerText = selectedIndex >= 0 && selectedIndex < question.Answers.Count
                        ? question.Answers[selectedIndex]
                        : "(no answer)",
                    CorrectAnswerIndex = question.CorrectAnswerIndex,
                    CorrectAnswerText = question.Answers[question.CorrectAnswerIndex],
                    IsCorrect = selectedIndex == question.CorrectAnswerIndex
                });
            }

            report.PlayerResults.Add(playerResult);
        }

        _logger.LogInformation("Built game report for {PlayerCount} players, {QuestionCount} questions",
            report.PlayerResults.Count, report.TotalQuestions);

        return report;
    }

    public async Task TriggerCorrectionFunctionAsync(GameReport report)
    {
        var functionUrl = _configuration["AzureCorrectionFunction:Url"];
        if (string.IsNullOrEmpty(functionUrl))
        {
            _logger.LogWarning("Azure Correction Function URL not configured — skipping");
            return;
        }

        _logger.LogInformation("Triggering Azure Correction Function at {Url}", functionUrl);
        var response = await _httpClient.PostAsJsonAsync(functionUrl, report);
        response.EnsureSuccessStatusCode();

        _logger.LogInformation("Azure Correction Function completed successfully");
    }
}
