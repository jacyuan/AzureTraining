using System.Text.Json;
using Azure.Messaging.ServiceBus;
using Azure.Messaging.ServiceBus.Administration;
using AzureTest.Models;

namespace AzureTest.Services;

public class ServiceBusTopicService : IServiceBusTopicService, IAsyncDisposable
{
    private readonly ILogger<ServiceBusTopicService> _logger;
    private readonly string? _connectionString;
    private readonly string _gameEventsTopic;
    private readonly string _playerAnswersTopic;

    private ServiceBusClient? _client;
    private ServiceBusAdministrationClient? _adminClient;
    private ServiceBusProcessor? _gameEventsProcessor;
    private ServiceBusProcessor? _playerAnswersProcessor;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public ServiceBusTopicService(IConfiguration configuration, ILogger<ServiceBusTopicService> logger)
    {
        _logger = logger;
        _connectionString = configuration["AzureServiceBus:ConnectionString"];
        _gameEventsTopic = configuration["AzureServiceBus:GameEventsTopic"] ?? "game-events";
        _playerAnswersTopic = configuration["AzureServiceBus:PlayerAnswersTopic"] ?? "player-answers";
    }

    private ServiceBusClient GetClient()
    {
        if (string.IsNullOrWhiteSpace(_connectionString))
            throw new InvalidOperationException(
                "Azure Service Bus connection string is not configured. " +
                "Set 'AzureServiceBus:ConnectionString' in appsettings.json or environment variables.");

        _client ??= new ServiceBusClient(_connectionString);
        return _client;
    }

    private ServiceBusAdministrationClient GetAdminClient()
    {
        if (string.IsNullOrWhiteSpace(_connectionString))
            throw new InvalidOperationException(
                "Azure Service Bus connection string is not configured. " +
                "Set 'AzureServiceBus:ConnectionString' in appsettings.json or environment variables.");

        _adminClient ??= new ServiceBusAdministrationClient(_connectionString);
        return _adminClient;
    }

    public async Task EnsureTopicsExistAsync()
    {
        var admin = GetAdminClient();

        if (!await admin.TopicExistsAsync(_gameEventsTopic))
        {
            await admin.CreateTopicAsync(_gameEventsTopic);
            _logger.LogInformation("Created topic: {Topic}", _gameEventsTopic);
        }

        if (!await admin.TopicExistsAsync(_playerAnswersTopic))
        {
            await admin.CreateTopicAsync(_playerAnswersTopic);
            _logger.LogInformation("Created topic: {Topic}", _playerAnswersTopic);
        }

        // Backend subscription for game-events (used by GameEventProcessor)
        if (!await admin.SubscriptionExistsAsync(_gameEventsTopic, "backend"))
        {
            await admin.CreateSubscriptionAsync(_gameEventsTopic, "backend");
            _logger.LogInformation("Created subscription: {Topic}/backend", _gameEventsTopic);
        }

        // Host subscription for player-answers
        if (!await admin.SubscriptionExistsAsync(_playerAnswersTopic, "host"))
        {
            await admin.CreateSubscriptionAsync(_playerAnswersTopic, "host");
            _logger.LogInformation("Created subscription: {Topic}/host", _playerAnswersTopic);
        }
    }

    public async Task CreatePlayerSubscriptionAsync(string playerName)
    {
        var admin = GetAdminClient();
        var subscriptionName = $"player-{playerName.ToLowerInvariant()}";

        if (!await admin.SubscriptionExistsAsync(_gameEventsTopic, subscriptionName))
        {
            await admin.CreateSubscriptionAsync(_gameEventsTopic, subscriptionName);
            _logger.LogInformation("Created player subscription: {Topic}/{Sub}", _gameEventsTopic, subscriptionName);
        }
    }

    public async Task CleanupSubscriptionsAsync()
    {
        var admin = GetAdminClient();

        await foreach (var sub in admin.GetSubscriptionsAsync(_gameEventsTopic))
        {
            if (sub.SubscriptionName.StartsWith("player-"))
            {
                await admin.DeleteSubscriptionAsync(_gameEventsTopic, sub.SubscriptionName);
                _logger.LogInformation("Deleted subscription: {Topic}/{Sub}", _gameEventsTopic, sub.SubscriptionName);
            }
        }
    }

    public async Task PublishGameEventAsync(GameEvent gameEvent)
    {
        await using var sender = GetClient().CreateSender(_gameEventsTopic);

        var json = JsonSerializer.Serialize(gameEvent, gameEvent.GetType(), JsonOptions);
        var message = new ServiceBusMessage(json)
        {
            ContentType = "application/json",
            Subject = gameEvent.EventType
        };

        await sender.SendMessageAsync(message);
        _logger.LogInformation("Published {EventType} to {Topic}", gameEvent.EventType, _gameEventsTopic);
    }

    public async Task PublishPlayerAnswerAsync(QuestionAnsweredEvent answer)
    {
        await using var sender = GetClient().CreateSender(_playerAnswersTopic);

        var json = JsonSerializer.Serialize(answer, JsonOptions);
        var message = new ServiceBusMessage(json)
        {
            ContentType = "application/json",
            Subject = answer.EventType
        };

        await sender.SendMessageAsync(message);
        _logger.LogInformation("Published QuestionAnswered from {Player} to {Topic}", answer.PlayerName, _playerAnswersTopic);
    }

    public async Task StartProcessingGameEventsAsync(Func<GameEvent, Task> handler)
    {
        _gameEventsProcessor = GetClient().CreateProcessor(_gameEventsTopic, "backend", new ServiceBusProcessorOptions
        {
            AutoCompleteMessages = false,
            MaxConcurrentCalls = 1
        });

        _gameEventsProcessor.ProcessMessageAsync += async args =>
        {
            try
            {
                var gameEvent = DeserializeGameEvent(args.Message);
                if (gameEvent != null)
                {
                    await handler(gameEvent);
                }
                await args.CompleteMessageAsync(args.Message);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error processing game event");
            }
        };

        _gameEventsProcessor.ProcessErrorAsync += args =>
        {
            _logger.LogError(args.Exception, "Service Bus processor error on {Topic}/backend", _gameEventsTopic);
            return Task.CompletedTask;
        };

        await _gameEventsProcessor.StartProcessingAsync();
        _logger.LogInformation("Started processing game events from {Topic}/backend", _gameEventsTopic);
    }

    public async Task StartProcessingPlayerAnswersAsync(Func<QuestionAnsweredEvent, Task> handler)
    {
        _playerAnswersProcessor = GetClient().CreateProcessor(_playerAnswersTopic, "host", new ServiceBusProcessorOptions
        {
            AutoCompleteMessages = false,
            MaxConcurrentCalls = 1
        });

        _playerAnswersProcessor.ProcessMessageAsync += async args =>
        {
            try
            {
                var answer = JsonSerializer.Deserialize<QuestionAnsweredEvent>(args.Message.Body.ToString(), JsonOptions);
                if (answer != null)
                {
                    await handler(answer);
                }
                await args.CompleteMessageAsync(args.Message);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error processing player answer");
            }
        };

        _playerAnswersProcessor.ProcessErrorAsync += args =>
        {
            _logger.LogError(args.Exception, "Service Bus processor error on {Topic}/host", _playerAnswersTopic);
            return Task.CompletedTask;
        };

        await _playerAnswersProcessor.StartProcessingAsync();
        _logger.LogInformation("Started processing player answers from {Topic}/host", _playerAnswersTopic);
    }

    public async Task StopProcessingAsync()
    {
        if (_gameEventsProcessor != null)
        {
            await _gameEventsProcessor.StopProcessingAsync();
            await _gameEventsProcessor.DisposeAsync();
        }

        if (_playerAnswersProcessor != null)
        {
            await _playerAnswersProcessor.StopProcessingAsync();
            await _playerAnswersProcessor.DisposeAsync();
        }

        _logger.LogInformation("Stopped all Service Bus processors");
    }

    public async ValueTask DisposeAsync()
    {
        await StopProcessingAsync();
        if (_client != null)
            await _client.DisposeAsync();
    }

    private static GameEvent? DeserializeGameEvent(ServiceBusReceivedMessage message)
    {
        var body = message.Body.ToString();
        return message.Subject switch
        {
            "PlayerJoined" => JsonSerializer.Deserialize<PlayerJoinedEvent>(body, JsonOptions),
            "GameStarted" => JsonSerializer.Deserialize<GameStartedEvent>(body, JsonOptions),
            "QuestionSent" => JsonSerializer.Deserialize<QuestionSentEvent>(body, JsonOptions),
            "AllAnswered" => JsonSerializer.Deserialize<AllAnsweredEvent>(body, JsonOptions),
            "GameEnded" => JsonSerializer.Deserialize<GameEndedEvent>(body, JsonOptions),
            _ => null
        };
    }
}
