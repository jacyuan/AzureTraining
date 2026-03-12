using System.Net;
using System.Text.Json;
using Azure.Storage.Blobs;
using AzureTest.Models;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Microsoft.Extensions.Logging;

namespace GameCorrectionFunction;

public class CorrectGameFunction
{
    private readonly ILogger<CorrectGameFunction> _logger;

    public CorrectGameFunction(ILogger<CorrectGameFunction> logger)
    {
        _logger = logger;
    }

    [Function("CorrectGame")]
    public async Task<HttpResponseData> Run(
        [HttpTrigger(AuthorizationLevel.Function, "post")] HttpRequestData req)
    {
        var report = await JsonSerializer.DeserializeAsync<GameReport>(req.Body);
        if (report is null)
        {
            var badRequest = req.CreateResponse(HttpStatusCode.BadRequest);
            await badRequest.WriteStringAsync("Invalid or missing GameReport in request body.");
            return badRequest;
        }

        _logger.LogInformation("Correcting game: {Title}, {PlayerCount} players",
            report.QuizTitle, report.PlayerResults.Count);

        // --- Score each player ---
        foreach (var player in report.PlayerResults)
        {
            player.TotalCorrect = player.Answers.Count(a => a.IsCorrect);
            player.Score = player.TotalCorrect * 10; // 10 points per correct answer
        }

        // --- Generate summary ---
        var ranked = report.PlayerResults
            .OrderByDescending(p => p.Score)
            .ToList();

        var lines = ranked.Select((p, i) =>
            $"{i + 1}. {p.PlayerName} — {p.TotalCorrect}/{report.TotalQuestions} ({p.Score} pts)");
        report.Summary = $"Results:\n{string.Join("\n", lines)}";

        _logger.LogInformation("Scoring complete. Winner: {Winner}", ranked.FirstOrDefault()?.PlayerName);

        // --- Upload corrected report to Blob Storage ---
        var connectionString = Environment.GetEnvironmentVariable("AzureBlobStorage__ConnectionString");
        var containerName = Environment.GetEnvironmentVariable("AzureBlobStorage__ContainerName") ?? "game-reports";

        if (!string.IsNullOrEmpty(connectionString))
        {
            var blobServiceClient = new BlobServiceClient(connectionString);
            var containerClient = blobServiceClient.GetBlobContainerClient(containerName);
            await containerClient.CreateIfNotExistsAsync();

            var blobName = $"report-{report.PlayedAt:yyyyMMdd-HHmmss}.json";
            var blobClient = containerClient.GetBlobClient(blobName);

            var json = JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true });
            using var stream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(json));
            await blobClient.UploadAsync(stream, overwrite: true);

            _logger.LogInformation("Uploaded corrected report to blob: {BlobName}", blobName);
        }
        else
        {
            _logger.LogWarning("Blob Storage not configured — skipping upload");
        }

        // --- Return corrected report ---
        var response = req.CreateResponse(HttpStatusCode.OK);
        await response.WriteAsJsonAsync(report);
        return response;
    }
}
