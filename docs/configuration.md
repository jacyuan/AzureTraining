# Configuration

## AzureTest — `appsettings.json`

```json
{
  "Logging": {
    "LogLevel": {
      "Default": "Information",
      "Microsoft.AspNetCore": "Warning"
    }
  },
  "AllowedHosts": "*",
  "AzureServiceBus": {
    "ConnectionString": "",
    "GameEventsTopic": "game-events",
    "PlayerAnswersTopic": "player-answers"
  },
  "AzureCorrectionFunction": {
    "Url": ""
  }
}
```

| Setting | Default | Read By | Behavior When Empty |
|---------|---------|---------|---------------------|
| `AzureServiceBus:ConnectionString` | `""` | `ServiceBusTopicService` constructor | `GetClient()`/`GetAdminClient()` throw `InvalidOperationException`. `GameEventProcessor` catches it, logs warning, disables background processing. App runs without real-time events. |
| `AzureServiceBus:GameEventsTopic` | `"game-events"` | `ServiceBusTopicService` constructor | Falls back to `"game-events"` via `?? "game-events"` |
| `AzureServiceBus:PlayerAnswersTopic` | `"player-answers"` | `ServiceBusTopicService` constructor | Falls back to `"player-answers"` via `?? "player-answers"` |
| `AzureCorrectionFunction:Url` | `""` | `GameReportService.TriggerCorrectionFunctionAsync()` | Logs warning, skips function call. Game ends without scoring. |

Local function URL: `http://localhost:7071/api/CorrectGame`

`appsettings.Development.json` exists but is empty (no dev overrides).

## GameCorrectionFunction — `local.settings.json`

```json
{
  "IsEncrypted": false,
  "Values": {
    "AzureWebJobsStorage": "UseDevelopmentStorage=true",
    "FUNCTIONS_WORKER_RUNTIME": "dotnet-isolated",
    "AzureBlobStorage__ConnectionString": "",
    "AzureBlobStorage__ContainerName": "game-reports"
  }
}
```

| Setting | Default | Read By | Behavior When Empty |
|---------|---------|---------|---------------------|
| `AzureWebJobsStorage` | `"UseDevelopmentStorage=true"` | Azure Functions host | Required by runtime. Uses Azurite for local dev. |
| `FUNCTIONS_WORKER_RUNTIME` | `"dotnet-isolated"` | Azure Functions host | Must be `"dotnet-isolated"` for isolated worker model. |
| `AzureBlobStorage__ConnectionString` | `""` | `CorrectGameFunction.Run()` via `Environment.GetEnvironmentVariable()` | Logs warning "Blob Storage not configured — skipping upload". Function still scores and returns report. |
| `AzureBlobStorage__ContainerName` | `"game-reports"` | `CorrectGameFunction.Run()` via `Environment.GetEnvironmentVariable()` | Falls back to `"game-reports"` via `?? "game-reports"` |

Note: The function reads config from environment variables (not `IConfiguration`), using `__` (double underscore) — the Azure Functions convention for nested config keys, equivalent to `:` in appsettings.json.

## GameCorrectionFunction — `host.json`

```json
{
  "version": "2.0",
  "logging": {
    "applicationInsights": {
      "samplingSettings": {
        "isEnabled": true,
        "excludedTypes": "Request"
      }
    }
  }
}
```

Application Insights telemetry sampling is enabled. `Request` type is excluded from sampling (all request telemetry is captured).

## Azure Resources Required

| Resource | Used By | Required? | What Happens Without It |
|----------|---------|-----------|------------------------|
| Service Bus namespace | AzureTest (`ServiceBusTopicService`) | No | `GameEventProcessor` disables itself. No real-time event flow. Game state still works via REST. |
| Service Bus topics (`game-events`, `player-answers`) | AzureTest | Auto-created | `EnsureTopicsExistAsync()` creates them if they don't exist (needs Manage permission). |
| Service Bus subscriptions (`backend`, `host`, `player-{name}`) | AzureTest | Auto-created | Created by `EnsureTopicsExistAsync()` and `CreatePlayerSubscriptionAsync()`. |
| Function App (isolated worker, .NET 9) | GameCorrectionFunction | No | No scoring. `GameReportService` logs warning and skips. |
| Blob Storage account | GameCorrectionFunction | No | Function still scores and returns report, just doesn't persist it. |
| Blob container (`game-reports`) | GameCorrectionFunction | Auto-created | `CreateIfNotExistsAsync()` creates it on first upload. |
