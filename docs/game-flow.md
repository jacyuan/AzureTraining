# Game Flow

## Lifecycle

```
Lobby → InProgress → Finished
```

Managed by `GamePhase` enum in `GameState.cs`. Transitions enforced by `GameService` under `lock (_lock)`. Only forward transitions: Lobby→InProgress (via `StartGame()`), InProgress→Finished (via `EndGame()`). `Reset()` replaces the entire `GameState` with a fresh instance.

## Step-by-Step

### 1. Players Join

```
Browser → POST /api/game/join { "playerName": "Alice" }
  → GameController.Join():
      ├── Validates playerName is not null/whitespace → 400 if empty
      └── try/catch InvalidOperationException → 400 with message
  → GameService.AddPlayer("Alice"):
      ├── Validates phase == Lobby → throws "Cannot join: game already started."
      ├── Validates no duplicate: case-insensitive check (StringComparison.OrdinalIgnoreCase)
      │   → throws "Player 'Alice' already joined."
      ├── Creates PlayerInfo { Name = "Alice", JoinedAt = DateTimeOffset.UtcNow }
      ├── Adds to _state.Players list
      └── Initializes _state.AllAnswers["Alice"] = empty List<int>
  → ServiceBusTopicService.CreatePlayerSubscriptionAsync("Alice"):
      └── Creates subscription "player-alice" (lowercased) on game-events topic
          (only if it doesn't already exist, checked via admin.SubscriptionExistsAsync)
  → Publishes PlayerJoinedEvent to game-events topic:
      { EventType: "PlayerJoined", PlayerName: "Alice", AllPlayers: ["Alice", ...], Timestamp }
  → Returns 200 OK with PlayerInfo { Name, JoinedAt }
```

Note: The join endpoint does NOT broadcast via SSE directly — the published event flows through Service Bus → GameEventProcessor → SSE broadcast.

### 2. Host Starts Game

```
Browser → POST /api/game/start
  → GameController.Start():
      └── try/catch InvalidOperationException → 400 with message
  → GameService.StartGame():
      ├── Validates phase == Lobby → throws "Game already started."
      ├── Validates _state.Players.Count > 0 → throws "No players have joined."
      └── Sets _state.Phase = InProgress
  → Publishes GameStartedEvent to game-events topic:
      { EventType: "GameStarted", QuizTitle: "General Knowledge Quiz", TotalQuestions: 10, Timestamp }
  → Fires detached Task.Run (fire-and-forget with _ = discard):
      ├── await Task.Delay(10_000) — 10 second countdown before first question
      ├── GameService.AdvanceToNextQuestion():
      │   ├── Increments CurrentQuestionIndex from -1 → 0
      │   └── Clears CurrentAnswers dictionary
      └── Publishes QuestionSentEvent to game-events topic:
          { EventType: "QuestionSent", QuestionIndex: 0, QuestionText: "What is...",
            Answers: ["Berlin", "Madrid", "Paris", "Rome"], Timestamp }
  → Returns 200 OK immediately with { status: "Game started", totalQuestions: 10 }
```

Note: The 10s delay runs on a detached task — the HTTP response returns immediately.

### 3. Players Answer

```
Browser → POST /api/game/answer { "playerName": "Alice", "questionIndex": 0, "answerIndex": 2 }
  → GameController.Answer():
      ├── Validates playerName is not null/whitespace → 400 if empty
      └── Does NOT call GameService.RecordAnswer() directly
  → Creates QuestionAnsweredEvent { EventType: "QuestionAnswered", PlayerName, QuestionIndex, AnswerIndex }
  → Publishes to player-answers topic (NOT game-events)
  → Returns 200 OK immediately with { status: "Answer submitted" }

  --- Async via Service Bus ---

  → GameEventProcessor player-answers callback picks it up:
      → GameService.RecordAnswer("Alice", 0, 2):
          ├── Validates phase == InProgress → returns false if not
          ├── Validates questionIndex == CurrentQuestionIndex → returns false if mismatch
          ├── Validates no duplicate: CurrentAnswers.ContainsKey("Alice") → returns false
          ├── Stores CurrentAnswers["Alice"] = 2
          └── Stores in AllAnswers["Alice"]:
              ├── Pads with -1 if gaps: while (answers.Count <= questionIndex) answers.Add(-1)
              └── Sets answers[questionIndex] = 2
      → SSE broadcast: SseMessage { EventType: "QuestionAnswered", Data: answer }
```

Important: Answer submission is async — the POST returns immediately, but the answer is recorded later when the Service Bus message is processed by GameEventProcessor.

### 4. All Players Answered — Next Question

```
GameEventProcessor player-answers callback (continues from step 3):
  → GameService.HaveAllPlayersAnswered():
      └── Returns CurrentAnswers.Count >= Players.Count

  If true:
      → Creates AllAnsweredEvent { EventType: "AllAnswered", QuestionIndex, AnsweredCount }
      → Publishes to game-events topic
      → await Task.Delay(3000, CancellationToken.None) — 3 second pause
        (uses CancellationToken.None, NOT stoppingToken — delay always completes)
      → GameService.AdvanceToNextQuestion():
          ├── Increments CurrentQuestionIndex
          ├── Clears CurrentAnswers
          └── Returns Question if index < quiz.Questions.Count, else null

      If question exists (not null):
          → Publishes QuestionSentEvent to game-events topic
          → (back to step 3, next question cycle)

      If null (no more questions):
          → Continues to step 5 (game end)
```

### 5. Game Ends

```
GameEventProcessor player-answers callback (continues from step 4):
  → GameService.EndGame():
      └── Sets _state.Phase = Finished
  → Creates GameEndedEvent { EventType: "GameEnded" }
      (GameEndedEvent has no additional payload — only base fields EventType + Timestamp)
  → Publishes to game-events topic
  → GameReportService.BuildReport():
      ├── Reads quiz via _gameService.GetQuiz() (readonly, no lock)
      ├── Reads state via _gameService.GetState() (returns reference under lock)
      ├── Creates GameReport { QuizTitle, PlayedAt: UtcNow, TotalQuestions }
      ├── Iterates state.AllAnswers (player name → answer index list):
      │   For each player:
      │     For each question (0 to quiz.Questions.Count - 1):
      │       ├── selectedIndex = answers[i] if exists, else -1
      │       ├── SelectedAnswerText = question.Answers[selectedIndex] if valid, else "(no answer)"
      │       ├── CorrectAnswerText = question.Answers[question.CorrectAnswerIndex]
      │       └── IsCorrect = (selectedIndex == question.CorrectAnswerIndex)
      └── Returns complete GameReport
          (Score and TotalCorrect are 0 at this point — computed by Azure Function)
          (Summary is null — generated by Azure Function)
  → GameReportService.TriggerCorrectionFunctionAsync(report):
      ├── Reads AzureCorrectionFunction:Url from IConfiguration
      ├── If empty/null: logs warning "Azure Correction Function URL not configured — skipping", returns
      ├── Logs "Triggering Azure Correction Function at {Url}"
      ├── _httpClient.PostAsJsonAsync(functionUrl, report) — sends full GameReport as JSON
      ├── response.EnsureSuccessStatusCode() — throws on non-2xx
      └── Logs "Azure Correction Function completed successfully"
```

### 6. Correction (Azure Function)

```
CorrectGameFunction.Run() — [Function("CorrectGame")]
  Trigger: [HttpTrigger(AuthorizationLevel.Function, "post")]
           (AuthorizationLevel.Function = requires function key in ?code= or x-functions-key header)

  → JsonSerializer.DeserializeAsync<GameReport>(req.Body)
      ├── If null: returns 400 "Invalid or missing GameReport in request body."
      └── Uses default System.Text.Json settings (no CamelCase — properties match C# names)

  → Score each player:
      foreach (player in report.PlayerResults):
          player.TotalCorrect = player.Answers.Count(a => a.IsCorrect)
          player.Score = player.TotalCorrect * 10   // 10 points per correct answer

  → Generate summary:
      ├── Ranks players by Score descending
      └── report.Summary = "Results:\n1. Alice — 8/10 (80 pts)\n2. Bob — 6/10 (60 pts)"

  → Upload to Blob Storage:
      ├── Reads AzureBlobStorage__ConnectionString from Environment.GetEnvironmentVariable()
      ├── Reads AzureBlobStorage__ContainerName (default: "game-reports")
      ├── If connection string empty: logs warning, skips upload
      ├── Creates BlobServiceClient → GetBlobContainerClient → CreateIfNotExistsAsync()
      ├── Blob name: report-{report.PlayedAt:yyyyMMdd-HHmmss}.json
      ├── Serializes with { WriteIndented = true }
      ├── Converts to MemoryStream via UTF8 encoding
      └── blobClient.UploadAsync(stream, overwrite: true)

  → Returns 200 OK with scored GameReport via response.WriteAsJsonAsync(report)
```

## Event Types

| Event | Class | Topic | Published By | Payload |
|-------|-------|-------|-------------|---------|
| `PlayerJoined` | `PlayerJoinedEvent` | game-events | `GameController.Join()` | `PlayerName: string`, `AllPlayers: List<string>` |
| `GameStarted` | `GameStartedEvent` | game-events | `GameController.Start()` | `QuizTitle: string`, `TotalQuestions: int` |
| `QuestionSent` | `QuestionSentEvent` | game-events | `GameController.Start()` (1st) / `GameEventProcessor` (rest) | `QuestionIndex: int`, `QuestionText: string`, `Answers: List<string>` |
| `QuestionAnswered` | `QuestionAnsweredEvent` | player-answers | `GameController.Answer()` | `PlayerName: string`, `QuestionIndex: int`, `AnswerIndex: int` |
| `AllAnswered` | `AllAnsweredEvent` | game-events | `GameEventProcessor` | `QuestionIndex: int`, `AnsweredCount: int` |
| `GameEnded` | `GameEndedEvent` | game-events | `GameEventProcessor` | _(no additional payload — base fields only: EventType + Timestamp)_ |

All events inherit from `GameEvent { EventType: string, Timestamp: DateTimeOffset (auto UtcNow) }`.

`SseMessage { EventType: string, Data: object }` is a separate wrapper class (NOT a GameEvent subclass) used only for SSE delivery.

## Message Routing

```
game-events topic
  ├── backend subscription    → GameEventProcessor game events callback
  │                              (ONLY broadcasts to SSE — no game logic here)
  └── player-{name} subscription → per-player (created on join, name lowercased)
                                    (created but not consumed by server — for future client-side use)

player-answers topic
  └── host subscription       → GameEventProcessor player answers callback
                                 (records answer, checks completion, advances/ends game)
```

Subscription creation:
- `backend` and `host` are created at startup by `EnsureTopicsExistAsync()`
- `player-{name}` subscriptions are created per-join by `CreatePlayerSubscriptionAsync()`
- `CleanupSubscriptionsAsync()` can delete all `player-*` subscriptions but is NOT called anywhere

Both processors use `MaxConcurrentCalls = 1` and `AutoCompleteMessages = false`. Messages are completed manually via `args.CompleteMessageAsync()` after successful handling. On error: exceptions are caught and logged, but the message is still completed (NOT abandoned or dead-lettered).

Deserialization: `PublishGameEventAsync()` sets `message.Subject = gameEvent.EventType`. The processor's `DeserializeGameEvent()` uses a switch expression on `message.Subject` to pick the correct concrete type. Unknown subjects return null (message is completed silently).

## API Endpoints

| Method | Path | Body | Purpose | Returns |
|--------|------|------|---------|---------|
| POST | `/api/game/join` | `JoinRequest { PlayerName }` | Join the lobby | `PlayerInfo { Name, JoinedAt }` |
| POST | `/api/game/start` | _(empty)_ | Start the quiz | `{ status, totalQuestions }` |
| POST | `/api/game/answer` | `AnswerRequest { PlayerName, QuestionIndex, AnswerIndex }` | Submit an answer | `{ status }` |
| GET | `/api/game/state` | — | Current game state | `GameState` |
| GET | `/api/game/players` | — | Player list | `List<PlayerInfo>` |
| GET | `/api/game/events?playerName=` | — | SSE stream | `text/event-stream` |

`JoinRequest` and `AnswerRequest` are `record` types defined at the bottom of `GameController.cs`.

The SSE endpoint (`GetEvents`) sets response headers `Content-Type: text/event-stream`, `Cache-Control: no-cache`, `Connection: keep-alive`. It reads from the player's channel using `await foreach` and writes `event: {EventType}\ndata: {json}\n\n` format. On client disconnect (`OperationCanceledException`), the `finally` block calls `sseManager.RemoveClient(playerName)`.

## Answer Tracking

`GameState` maintains two separate dictionaries:

- **`CurrentAnswers: Dictionary<string, int>`** — answers for the current question only. Cleared on each `AdvanceToNextQuestion()`. Used by `HaveAllPlayersAnswered()` (checks `Count >= Players.Count`). Prevents duplicate answers (checked via `ContainsKey`).

- **`AllAnswers: Dictionary<string, List<int>>`** — complete history across all questions. Initialized as empty list on `AddPlayer()`. Each player's list is indexed by question number. If a question was skipped (shouldn't happen normally), gaps are padded with -1 via `while (answers.Count <= questionIndex) answers.Add(-1)`. Persists through game end. Used by `GameReportService.BuildReport()` to assemble the full report.

## Timing

- **10 seconds**: Delay between `GameStarted` event and first `QuestionSent` (in `GameController.Start()` via detached `Task.Run`)
- **3 seconds**: Delay between `AllAnswered` event and next `QuestionSent` or `GameEnded` (in `GameEventProcessor` via `Task.Delay(3000, CancellationToken.None)`)

## Quiz Data

Hardcoded in `GameService.BuildQuiz()` as a static method. 10 general knowledge questions, each with 4 answer choices. Title: "General Knowledge Quiz". Questions cover: geography, astronomy, oceans, literature, chemistry, continents, history, elements, physics, linguistics.
