using System.Collections.Concurrent;
using System.Threading.Channels;
using AzureTest.Models;

namespace AzureTest.Services;

public class SseClientManager
{
    private readonly ConcurrentDictionary<string, Channel<SseMessage>> _clients = new();
    private readonly ILogger<SseClientManager> _logger;

    public SseClientManager(ILogger<SseClientManager> logger)
    {
        _logger = logger;
    }

    public Channel<SseMessage> AddClient(string playerName)
    {
        var channel = Channel.CreateBounded<SseMessage>(new BoundedChannelOptions(50)
        {
            FullMode = BoundedChannelFullMode.DropOldest
        });

        _clients[playerName] = channel;
        _logger.LogInformation("SSE client connected: {Player}", playerName);
        return channel;
    }

    public void RemoveClient(string playerName)
    {
        if (_clients.TryRemove(playerName, out var channel))
        {
            channel.Writer.TryComplete();
            _logger.LogInformation("SSE client disconnected: {Player}", playerName);
        }
    }

    public async Task BroadcastAsync(SseMessage message)
    {
        foreach (var (playerName, channel) in _clients)
        {
            try
            {
                await channel.Writer.WriteAsync(message);
            }
            catch (ChannelClosedException)
            {
                _clients.TryRemove(playerName, out _);
            }
        }
    }

    public async Task SendToPlayerAsync(string playerName, SseMessage message)
    {
        if (_clients.TryGetValue(playerName, out var channel))
        {
            try
            {
                await channel.Writer.WriteAsync(message);
            }
            catch (ChannelClosedException)
            {
                _clients.TryRemove(playerName, out _);
            }
        }
    }
}
