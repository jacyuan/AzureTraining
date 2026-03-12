# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## Build & Run

```bash
dotnet build                    # Build entire solution
dotnet run --project AzureTest  # Web API on https://localhost:7000 / http://localhost:5153
func start --cwd GameCorrectionFunction  # Azure Function on http://localhost:7071
```

No test project exists yet. No linter configured.

## Documentation

- [Architecture](docs/architecture.md) — project structure, how the two projects interact
- [Game Flow](docs/game-flow.md) — full lifecycle, event types, message routing, API endpoints
- [Key Patterns](docs/patterns.md) — event-driven design, thread safety, SSE, DI registration
- [Configuration](docs/configuration.md) — all settings for Service Bus, Blob Storage, and Azure Function
