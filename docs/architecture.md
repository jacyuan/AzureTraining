# Architecture

Two-project .NET 9 solution (`AzureTest.sln`) for a multiplayer quiz game with Azure integration.

## Projects

**AzureTest** (`Microsoft.NET.Sdk.Web`, net9.0) — ASP.NET Core Web API that hosts the game engine, a vanilla JS frontend, and real-time event streaming.
- NuGet: `Azure.Messaging.ServiceBus` 7.20.1, `Microsoft.AspNetCore.OpenApi` 9.0.9

**GameCorrectionFunction** (`Microsoft.NET.Sdk`, net9.0, isolated worker v4, `OutputType: Exe`) — Azure Function that scores a completed game and uploads the corrected report to Blob Storage. Has a `<ProjectReference>` to `AzureTest.csproj` for shared models.
- NuGet: `Azure.Storage.Blobs` 12.24.0, `Microsoft.Azure.Functions.Worker` 2.0.0, `Microsoft.Azure.Functions.Worker.Extensions.Http` 3.3.0, `Microsoft.Azure.Functions.Worker.Extensions.Http.AspNetCore` 2.0.0, `Microsoft.Azure.Functions.Worker.Sdk` 2.0.0

## Project Structure

```
AzureTest/
├── Program.cs                          # DI registration, middleware pipeline, SPA fallback
├── appsettings.json                    # Service Bus + correction function URL config
├── appsettings.Development.json        # Dev overrides (currently empty)
├── AzureTest.http                      # REST client test file
├── Controllers/
│   └── GameController.cs               # [ApiController] [Route("api/[controller]")] → /api/game
│                                       #   Uses primary constructor injection (gameService, topicService, sseManager)
│                                       #   Static JsonSerializerOptions with CamelCase policy
│                                       #   Defines JoinRequest and AnswerRequest records at bottom of file
│                                       #   5 REST endpoints + 1 SSE endpoint
├── Models/
│   ├── Game.cs                         # Quiz { Title, Questions }, Question { Index, Text, Answers, CorrectAnswerIndex }
│   ├── GameState.cs                    # GamePhase enum { Lobby, InProgress, Finished }
│                                       #   GameState { Phase, Players, CurrentQuestionIndex (-1 default), CurrentAnswers, AllAnswers }
│   ├── GameEvents.cs                   # Abstract GameEvent { EventType, Timestamp } base class
│                                       #   6 concrete types: PlayerJoinedEvent, GameStartedEvent, QuestionSentEvent,
│                                       #   QuestionAnsweredEvent, AllAnsweredEvent, GameEndedEvent
│                                       #   SseMessage { EventType, Data } — NOT a GameEvent subclass, separate wrapper
│   ├── GameReport.cs                   # GameReport { QuizTitle, PlayedAt, TotalQuestions, PlayerResults, Summary? }
│                                       #   PlayerResult { PlayerName, Answers, Score (TODO), TotalCorrect (TODO) }
│                                       #   PlayerAnswer { QuestionIndex, QuestionText, SelectedAnswerIndex/Text,
│                                       #     CorrectAnswerIndex/Text, IsCorrect }
│   └── PlayerInfo.cs                   # PlayerInfo { Name, JoinedAt (auto DateTimeOffset.UtcNow) }
├── Services/
│   ├── IGameService.cs                 # Interface: GetState(), GetQuiz(), GetPlayers(), AddPlayer(name),
│                                       #   StartGame(), GetCurrentQuestion(), AdvanceToNextQuestion(),
│                                       #   RecordAnswer(player, qIndex, aIndex), HaveAllPlayersAnswered(),
│                                       #   EndGame(), Reset()
│   ├── GameService.cs                  # Singleton, thread-safe (private object _lock)
│                                       #   Hardcoded 10-question "General Knowledge Quiz" via static BuildQuiz()
│                                       #   GetPlayers() returns a COPY of the list: [.. _state.Players]
│                                       #   GetQuiz() returns the readonly quiz reference (no lock needed)
│                                       #   AddPlayer() validates: case-insensitive duplicate check (OrdinalIgnoreCase)
│                                       #   RecordAnswer() pads AllAnswers with -1 for gaps: while(Count<=index) Add(-1)
│                                       #   Reset() replaces _state with fresh GameState (for new game)
│   ├── IServiceBusTopicService.cs      # Interface: EnsureTopicsExistAsync(), CreatePlayerSubscriptionAsync(name),
│                                       #   CleanupSubscriptionsAsync(), PublishGameEventAsync(event),
│                                       #   PublishPlayerAnswerAsync(answer), StartProcessingGameEventsAsync(handler),
│                                       #   StartProcessingPlayerAnswersAsync(handler), StopProcessingAsync()
│   ├── ServiceBusTopicService.cs       # Implements IServiceBusTopicService + IAsyncDisposable
│                                       #   Lazy client init via ??= pattern in GetClient()/GetAdminClient()
│                                       #   Two SDK clients: ServiceBusClient (messaging) + ServiceBusAdministrationClient (CRUD)
│                                       #   Senders: short-lived, created per-publish (await using var sender = ...)
│                                       #   Processors: long-lived fields, started once, stopped on shutdown
│                                       #   Polymorphic serialization: Serialize(event, event.GetType(), options)
│                                       #   Deserialization: switch on message.Subject header to pick concrete type
│                                       #   CleanupSubscriptionsAsync() exists but is NOT called anywhere currently
│   ├── IGameReportService.cs           # Interface: BuildReport(), TriggerCorrectionFunctionAsync(report)
│   ├── GameReportService.cs            # Assembles GameReport from GameService state + quiz
│                                       #   BuildReport(): synchronous, reads in-memory state only
│                                       #     Handles missing answers: index -1 → text "(no answer)"
│                                       #     Pre-computes IsCorrect per answer
│                                       #   TriggerCorrectionFunctionAsync(): HTTP POST via typed HttpClient
│                                       #     Graceful skip if URL not configured
│   ├── SseClientManager.cs             # ConcurrentDictionary<string, Channel<SseMessage>> keyed by player name
│                                       #   BoundedChannel capacity 50, DropOldest overflow policy
│                                       #   BroadcastAsync() writes to all, removes closed channels
│                                       #   SendToPlayerAsync() writes to specific player
│                                       #   RemoveClient() completes writer + removes from dict
│   └── GameEventProcessor.cs           # BackgroundService with 4 injected dependencies:
│                                       #   IServiceBusTopicService, IGameService, IGameReportService, SseClientManager
│                                       #   Game events callback: ONLY broadcasts to SSE (no game logic)
│                                       #   Player answers callback: records answer, checks completion, advances/ends game
│                                       #   Keeps alive via Task.Delay(Timeout.Infinite, stoppingToken)
│                                       #   On shutdown: catches OperationCanceledException, calls StopProcessingAsync()
└── wwwroot/
    ├── index.html                      # 4-screen SPA (Join → Lobby → Question → Results)
    ├── css/style.css                   # Quiz UI styling
    └── js/app.js                       # Vanilla JS: REST calls + EventSource SSE client

GameCorrectionFunction/
├── Program.cs                          # Minimal: new HostBuilder().ConfigureFunctionsWebApplication().Build().Run()
├── CorrectGameFunction.cs              # [Function("CorrectGame")]
│                                       #   [HttpTrigger(AuthorizationLevel.Function, "post")] — requires function key
│                                       #   Deserializes GameReport from request body (400 if null)
│                                       #   Scoring: TotalCorrect = count(IsCorrect), Score = TotalCorrect * 10
│                                       #   Summary: ranked list "1. Name — X/Y (Z pts)"
│                                       #   Blob upload: report-{yyyyMMdd-HHmmss}.json, overwrite:true
│                                       #   Returns scored report as JSON (200 OK)
├── host.json                           # version 2.0, Application Insights sampling enabled, excludes Request type
└── local.settings.json                 # IsEncrypted: false, env vars for runtime + blob storage
```

## Program.cs — Middleware Pipeline

```csharp
// Service registration
builder.Services.AddControllers();                                         // Controller-based routing
builder.Services.AddOpenApi();                                             // OpenAPI/Swagger support
builder.Services.AddProblemDetails();                                      // RFC 7807 error responses
builder.Services.AddSingleton<IGameService, GameService>();                // Thread-safe game state
builder.Services.AddSingleton<IServiceBusTopicService, ServiceBusTopicService>();  // Service Bus clients
builder.Services.AddHttpClient<IGameReportService, GameReportService>();   // Typed HttpClient (IHttpClientFactory)
builder.Services.AddSingleton<SseClientManager>();                         // SSE connection manager
builder.Services.AddHostedService<GameEventProcessor>();                   // Background processor

// Middleware (order matters)
app.MapOpenApi();              // Only in Development environment
app.UseExceptionHandler();     // Global exception → ProblemDetails
app.UseHttpsRedirection();     // HTTP → HTTPS redirect
app.UseStaticFiles();          // Serves wwwroot/ files
app.UseRouting();              // Endpoint routing
app.UseAuthorization();        // Auth middleware (no auth configured, passthrough)
app.MapControllers();          // Maps [ApiController] routes
app.MapFallbackToFile("index.html");  // SPA fallback — any unmatched route → index.html
```

All services are singletons because they share in-memory game state. `GameReportService` is the exception — registered via `AddHttpClient` which manages it as transient internally, but with a singleton-scoped `HttpClient` from `IHttpClientFactory`.

## How the Projects Connect

At build time: `GameCorrectionFunction.csproj` has a `<ProjectReference>` to `AzureTest.csproj` for shared model classes (`GameReport`, `PlayerResult`, `PlayerAnswer`, and transitively `Quiz`, `Question`, `GameState`).

At runtime: The Web API calls the function via HTTP POST. `GameReportService.TriggerCorrectionFunctionAsync()` serializes the `GameReport` and sends it to the function's `/api/CorrectGame` endpoint using `HttpClient.PostAsJsonAsync()`. The function responds with the scored report as JSON.

## Frontend

Vanilla HTML/CSS/JS in `wwwroot/` — no build step, no framework. Four screens (Join → Lobby → Question → Results) driven by `EventSource` SSE connection to `/api/game/events?playerName=`. Static files served by `UseStaticFiles()` middleware, with `MapFallbackToFile("index.html")` for SPA routing.
