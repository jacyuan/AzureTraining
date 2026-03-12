using AzureTest.Models;

namespace AzureTest.Services;

public interface IServiceBusTopicService
{
    Task EnsureTopicsExistAsync();
    Task CreatePlayerSubscriptionAsync(string playerName);
    Task CleanupSubscriptionsAsync();

    Task PublishGameEventAsync(GameEvent gameEvent);
    Task PublishPlayerAnswerAsync(QuestionAnsweredEvent answer);

    Task StartProcessingGameEventsAsync(Func<GameEvent, Task> handler);
    Task StartProcessingPlayerAnswersAsync(Func<QuestionAnsweredEvent, Task> handler);
    Task StopProcessingAsync();
}
