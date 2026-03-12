using System.Text.Json;
using AzureTest.Models;
using AzureTest.Services;
using Microsoft.AspNetCore.Mvc;

namespace AzureTest.Controllers;

[ApiController]
[Route("api/[controller]")]
public class GameController(
    IGameService gameService,
    IServiceBusTopicService topicService,
    SseClientManager sseManager) : ControllerBase
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    [HttpPost("join")]
    public async Task<IActionResult> Join([FromBody] JoinRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.PlayerName))
            return BadRequest("Player name is required.");

        try
        {
            var player = gameService.AddPlayer(request.PlayerName);
            await topicService.CreatePlayerSubscriptionAsync(request.PlayerName);

            var joinedEvent = new PlayerJoinedEvent
            {
                EventType = "PlayerJoined",
                PlayerName = request.PlayerName,
                AllPlayers = gameService.GetPlayers().Select(p => p.Name).ToList()
            };
            await topicService.PublishGameEventAsync(joinedEvent);

            return Ok(player);
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(ex.Message);
        }
    }

    [HttpPost("start")]
    public async Task<IActionResult> Start()
    {
        try
        {
            gameService.StartGame();

            var quiz = gameService.GetQuiz();
            var startedEvent = new GameStartedEvent
            {
                EventType = "GameStarted",
                QuizTitle = quiz.Title,
                TotalQuestions = quiz.Questions.Count
            };
            await topicService.PublishGameEventAsync(startedEvent);

            _ = Task.Run(async () =>
            {
                await Task.Delay(10_000);

                var question = gameService.AdvanceToNextQuestion();
                if (question != null)
                {
                    var questionEvent = new QuestionSentEvent
                    {
                        EventType = "QuestionSent",
                        QuestionIndex = question.Index,
                        QuestionText = question.Text,
                        Answers = question.Answers
                    };
                    await topicService.PublishGameEventAsync(questionEvent);
                }
            });

            return Ok(new { status = "Game started", totalQuestions = quiz.Questions.Count });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(ex.Message);
        }
    }

    [HttpPost("answer")]
    public async Task<IActionResult> Answer([FromBody] AnswerRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.PlayerName))
            return BadRequest("Player name is required.");

        var answer = new QuestionAnsweredEvent
        {
            EventType = "QuestionAnswered",
            PlayerName = request.PlayerName,
            QuestionIndex = request.QuestionIndex,
            AnswerIndex = request.AnswerIndex
        };
        await topicService.PublishPlayerAnswerAsync(answer);

        return Ok(new { status = "Answer submitted" });
    }

    [HttpGet("state")]
    public IActionResult GetState()
    {
        return Ok(gameService.GetState());
    }

    [HttpGet("players")]
    public IActionResult GetPlayers()
    {
        return Ok(gameService.GetPlayers());
    }

    [HttpGet("events")]
    public async Task GetEvents([FromQuery] string playerName, CancellationToken ct)
    {
        Response.Headers.Append("Content-Type", "text/event-stream");
        Response.Headers.Append("Cache-Control", "no-cache");
        Response.Headers.Append("Connection", "keep-alive");

        var channel = sseManager.AddClient(playerName);
        try
        {
            await foreach (var message in channel.Reader.ReadAllAsync(ct))
            {
                var json = JsonSerializer.Serialize(message.Data, JsonOptions);
                await Response.WriteAsync($"event: {message.EventType}\ndata: {json}\n\n", ct);
                await Response.Body.FlushAsync(ct);
            }
        }
        catch (OperationCanceledException)
        {
            // Client disconnected
        }
        finally
        {
            sseManager.RemoveClient(playerName);
        }
    }
}

public record JoinRequest(string PlayerName);
public record AnswerRequest(string PlayerName, int QuestionIndex, int AnswerIndex);
