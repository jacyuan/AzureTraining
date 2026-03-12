# Azure Quiz Game

A multiplayer quiz game built with .NET 9, Azure Service Bus, and Azure Functions.

Players join a lobby, answer timed questions in real-time via Server-Sent Events, and get scored by an Azure Function when the game ends.

## How It Works

```
Browser ──REST + SSE──→ AzureTest (Web API)
                            │
                    Azure Service Bus
                     (game-events + player-answers topics)
                            │
                    GameEventProcessor ──HTTP POST──→ GameCorrectionFunction
                                                          │
                                                     Blob Storage
                                                   (scored report JSON)
```

1. Players join via the browser UI and wait in a lobby
2. Host starts the game — questions are delivered one at a time through SSE
3. Each answer flows through Service Bus; when all players answer, the next question is sent
4. When questions run out, the API builds a report (all answers vs correct answers) and sends it to an Azure Function
5. The function scores each player, generates a summary, and uploads the result to Blob Storage

## Projects

| Project | What it does |
|---------|-------------|
| **AzureTest** | ASP.NET Core Web API — game engine, vanilla JS frontend, SSE streaming, Service Bus pub/sub |
| **GameCorrectionFunction** | Azure Function (isolated worker) — scores players, uploads report to Blob Storage |

The function references the API project for shared models (`GameReport`, `PlayerResult`, `PlayerAnswer`).

## Quick Start

```bash
dotnet build

# Terminal 1 — Web API
dotnet run --project AzureTest

# Terminal 2 — Azure Function (requires Azure Functions Core Tools)
func start --cwd GameCorrectionFunction
```

Set connection strings in `AzureTest/appsettings.json` and `GameCorrectionFunction/local.settings.json`. The app runs without Azure services configured — features degrade gracefully.

## Documentation

- [Architecture](docs/architecture.md) — project structure, file responsibilities, DI registration
- [Game Flow](docs/game-flow.md) — full lifecycle, event types, message routing, API endpoints
- [Key Patterns](docs/patterns.md) — event-driven design, thread safety, SSE channels, Service Bus management
- [Configuration](docs/configuration.md) — all settings, defaults, and required Azure resources
