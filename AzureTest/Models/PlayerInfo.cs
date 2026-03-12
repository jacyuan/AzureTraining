namespace AzureTest.Models;

public class PlayerInfo
{
    public string Name { get; set; } = string.Empty;
    public DateTimeOffset JoinedAt { get; set; } = DateTimeOffset.UtcNow;
}
