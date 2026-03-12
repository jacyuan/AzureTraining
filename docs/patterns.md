# Key Patterns

## Event-Driven Architecture

All game state changes propagate through Azure Service Bus topics. Two topics split responsibilities:

- **`game-events`** — server-to-client broadcasts (PlayerJoined, GameStarted, QuestionSent, AllAnswered, GameEnded). Has a `backend` subscription for the server processor and a `player-{name}` subscription per player.
- **`player-answers`** — client-to-server answer submissions (QuestionAnswered). Has a single `host` subscription consumed by `GameEventProcessor`.

The game events callback in `GameEventProcessor` ONLY broadcasts to SSE — it does no game logic. All game progression logic (recording answers, checking completion, advancing questions, ending the game) lives in the player answers callback.

## JSON Serialization

Consistent `CamelCase` policy across all serialization points:

- **GameController**: static `JsonSerializerOptions` with `PropertyNamingPolicy.CamelCase` — used for SSE data serialization
- **ServiceBusTopicService**: static `JsonSerializerOptions` with `PropertyNamingPolicy.CamelCase` — used for Service Bus message bodies
- **CorrectGameFunction**: uses default `JsonSerializer.DeserializeAsync<GameReport>()` for input (no explicit CamelCase) and `response.WriteAsJsonAsync()` for output; blob upload uses `new JsonSerializerOptions { WriteIndented = true }`

Polymorphic serialization in `PublishGameEventAsync()`: uses `JsonSerializer.Serialize(gameEvent, gameEvent.GetType(), JsonOptions)` — passing the runtime type ensures derived class properties are included, not just the base `GameEvent` fields.

## Thread Safety

`GameService` protects all mutable `GameState` access with a private `object _lock`. Every public method that touches `_state` wraps its body in `lock (_lock) { ... }`. Exception: `GetQuiz()` has no lock because `_quiz` is readonly after construction.

`GetPlayers()` returns a copy of the list (`[.. _state.Players]` — spread into new list) to prevent callers from mutating the internal collection.

`GetState()` returns the actual `_state` reference (not a copy) — callers could technically mutate it outside the lock. This works because the only callers that modify state go through other locked methods.

## Channel-Based SSE

`SseClientManager` holds a `ConcurrentDictionary<string, Channel<SseMessage>>` keyed by player name.

- **`AddClient(playerName)`** — creates a `Channel.CreateBounded<SseMessage>` with `BoundedChannelOptions(50)` and `FullMode = BoundedChannelFullMode.DropOldest`. Overwrites any existing channel for the same player name (reconnection). Returns the channel.
- **`BroadcastAsync(message)`** — iterates all entries, writes to each channel. Catches `ChannelClosedException` and removes dead clients via `TryRemove`.
- **`SendToPlayerAsync(playerName, message)`** — looks up single channel via `TryGetValue`, writes to it. Same `ChannelClosedException` cleanup.
- **`RemoveClient(playerName)`** — removes via `TryRemove`, then calls `channel.Writer.TryComplete()` to signal end of stream.

The controller endpoint (`GameController.GetEvents()`):
1. Sets response headers: `Content-Type: text/event-stream`, `Cache-Control: no-cache`, `Connection: keep-alive`
2. Calls `sseManager.AddClient(playerName)` to get a channel
3. Reads via `await foreach (var message in channel.Reader.ReadAllAsync(ct))`
4. Writes SSE wire format: `event: {message.EventType}\ndata: {json}\n\n`
5. Flushes after each message: `await Response.Body.FlushAsync(ct)`
6. Catches `OperationCanceledException` (client disconnect)
7. `finally` block calls `sseManager.RemoveClient(playerName)`

## Service Bus Topic Management

`ServiceBusTopicService` implements both `IServiceBusTopicService` and `IAsyncDisposable`.

**Two Azure SDK clients** (lazy-initialized via `??=` pattern in private getter methods):
- **`ServiceBusAdministrationClient`** — CRUD for topics and subscriptions. Both `GetClient()` and `GetAdminClient()` throw `InvalidOperationException` with a descriptive message if connection string is empty.
- **`ServiceBusClient`** — messaging (senders and processors).

**Senders** are short-lived and disposed per-publish:
```csharp
await using var sender = GetClient().CreateSender(topicName);
```

**Processors** are long-lived fields (`_gameEventsProcessor`, `_playerAnswersProcessor`), created once in `StartProcessing*Async()`, stored as class fields, and stopped/disposed in `StopProcessingAsync()`.

**Processor options**: `MaxConcurrentCalls = 1` (ordered processing, no parallelism), `AutoCompleteMessages = false` (explicit completion required).

**Error handling in processors**: Both processors wrap the handler in try/catch. On success, `args.CompleteMessageAsync()` is called. On exception, the error is logged but the message is NOT explicitly completed, abandoned, or dead-lettered — the Service Bus lock timeout will eventually release it for redelivery.

**Message format**: JSON body with `ContentType = "application/json"` and `Subject = gameEvent.EventType`. The Subject header is used for deserialization dispatch via a switch expression in `DeserializeGameEvent()`. Unknown Subject values return null (message completed silently).

**Subscription management**:
- `EnsureTopicsExistAsync()`: Creates both topics + `backend` subscription (game-events) + `host` subscription (player-answers). Idempotent — checks existence first.
- `CreatePlayerSubscriptionAsync(name)`: Creates `player-{name.ToLowerInvariant()}` subscription on game-events topic. Idempotent.
- `CleanupSubscriptionsAsync()`: Deletes all subscriptions on game-events starting with `player-`. Exists but is NOT wired up anywhere.

**Disposal**: `DisposeAsync()` calls `StopProcessingAsync()` (stops and disposes both processors), then disposes the `ServiceBusClient`.

## Background Processing

`GameEventProcessor` extends `BackgroundService` (registered via `AddHostedService<GameEventProcessor>()`).

Constructor injects 4 dependencies: `IServiceBusTopicService`, `IGameService`, `IGameReportService`, `SseClientManager`.

`ExecuteAsync(CancellationToken stoppingToken)`:
1. `EnsureTopicsExistAsync()` — wrapped in try/catch for `InvalidOperationException`. If Service Bus isn't configured, logs warning and **returns early** (processor disabled, app continues).
2. `StartProcessingGameEventsAsync(callback)` — the callback receives deserialized `GameEvent`, wraps it in `SseMessage`, and calls `_sseManager.BroadcastAsync()`. No game logic.
3. `StartProcessingPlayerAnswersAsync(callback)` — the callback:
   - Calls `RecordAnswer()` on game service
   - Broadcasts `QuestionAnswered` to SSE
   - Checks `HaveAllPlayersAnswered()` — if true:
     - Publishes `AllAnsweredEvent`
     - Waits 3 seconds (`Task.Delay(3000, CancellationToken.None)`)
     - Advances to next question or ends game
     - On game end: builds report and triggers correction function
4. `Task.Delay(Timeout.Infinite, stoppingToken)` — blocks until app shutdown
5. Catches `OperationCanceledException` (expected on shutdown)
6. Calls `StopProcessingAsync()` to clean up processors

## Typed HttpClient

`GameReportService` receives an `HttpClient` via constructor injection. Registered with `AddHttpClient<IGameReportService, GameReportService>()` in `Program.cs`. This uses `IHttpClientFactory` under the hood for connection pooling and DNS rotation, avoiding socket exhaustion.

The service also injects `IGameService` (to read game state/quiz), `IConfiguration` (to read function URL), and `ILogger`.

`TriggerCorrectionFunctionAsync()` uses `_httpClient.PostAsJsonAsync(functionUrl, report)` (from `System.Net.Http.Json`) and calls `response.EnsureSuccessStatusCode()` which throws `HttpRequestException` on non-2xx responses.

## Graceful Degradation

Multiple services handle missing configuration without crashing:

- **`ServiceBusTopicService.GetClient()` / `GetAdminClient()`**: throw `InvalidOperationException` if connection string is null/whitespace. The error message says: "Set 'AzureServiceBus:ConnectionString' in appsettings.json or environment variables."
- **`GameEventProcessor.ExecuteAsync()`**: catches the above exception, logs "Service Bus not configured, background processor disabled: {Message}", and returns. The app runs without real-time events.
- **`GameReportService.TriggerCorrectionFunctionAsync()`**: if `AzureCorrectionFunction:Url` config value is null/empty, logs warning "Azure Correction Function URL not configured — skipping" and returns without calling.
- **`CorrectGameFunction.Run()`**: if `AzureBlobStorage__ConnectionString` env var is null/empty, logs warning "Blob Storage not configured — skipping upload" and still returns the scored report.
