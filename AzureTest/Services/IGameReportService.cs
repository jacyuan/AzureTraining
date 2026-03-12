using AzureTest.Models;

namespace AzureTest.Services;

public interface IGameReportService
{
    GameReport BuildReport();
    Task TriggerCorrectionFunctionAsync(GameReport report);
}
