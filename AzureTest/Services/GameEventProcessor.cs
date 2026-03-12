using AzureTest.Models;

namespace AzureTest.Services;

public class GameEventProcessor : BackgroundService
{
    private readonly IServiceBusTopicService _topicService;
    private readonly IGameService _gameService;
    private readonly IGameReportService _reportService;
    private readonly SseClientManager _sseManager;
    private readonly ILogger<GameEventProcessor> _logger;

    public GameEventProcessor(
        IServiceBusTopicService topicService,
        IGameService gameService,
        IGameReportService reportService,
        SseClientManager sseManager,
        ILogger<GameEventProcessor> logger)
    {
        _topicService = topicService;
        _gameService = gameService;
        _reportService = reportService;
        _sseManager = sseManager;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await _topicService.EnsureTopicsExistAsync();
        }
        catch (InvalidOperationException ex)
        {
            _logger.LogWarning("Service Bus not configured, background processor disabled: {Message}", ex.Message);
            return;
        }

        await _topicService.StartProcessingGameEventsAsync(async gameEvent =>
        {
            _logger.LogInformation("Received game event: {EventType}", gameEvent.EventType);

            await _sseManager.BroadcastAsync(new SseMessage
            {
                EventType = gameEvent.EventType,
                Data = gameEvent
            });
        });

        await _topicService.StartProcessingPlayerAnswersAsync(async answer =>
        {
            _logger.LogInformation("Player {Player} answered question {Q} with {A}",
                answer.PlayerName, answer.QuestionIndex, answer.AnswerIndex);

            _gameService.RecordAnswer(answer.PlayerName, answer.QuestionIndex, answer.AnswerIndex);

            await _sseManager.BroadcastAsync(new SseMessage
            {
                EventType = "QuestionAnswered",
                Data = answer
            });

            if (_gameService.HaveAllPlayersAnswered())
            {
                _logger.LogInformation("All players answered question {Q}", answer.QuestionIndex);

                var allAnswered = new AllAnsweredEvent
                {
                    EventType = "AllAnswered",
                    QuestionIndex = answer.QuestionIndex,
                    AnsweredCount = _gameService.GetPlayers().Count
                };
                await _topicService.PublishGameEventAsync(allAnswered);

                await Task.Delay(3000, CancellationToken.None);

                var nextQuestion = _gameService.AdvanceToNextQuestion();
                if (nextQuestion != null)
                {
                    var questionEvent = new QuestionSentEvent
                    {
                        EventType = "QuestionSent",
                        QuestionIndex = nextQuestion.Index,
                        QuestionText = nextQuestion.Text,
                        Answers = nextQuestion.Answers
                    };
                    await _topicService.PublishGameEventAsync(questionEvent);
                }
                else
                {
                    _gameService.EndGame();
                    var endEvent = new GameEndedEvent { EventType = "GameEnded" };
                    await _topicService.PublishGameEventAsync(endEvent);

                    var report = _reportService.BuildReport();
                    await _reportService.TriggerCorrectionFunctionAsync(report);
                }
            }
        });

        _logger.LogInformation("Game event processor started");

        try
        {
            await Task.Delay(Timeout.Infinite, stoppingToken);
        }
        catch (OperationCanceledException)
        {
            // Expected on shutdown
        }

        await _topicService.StopProcessingAsync();
    }
}
