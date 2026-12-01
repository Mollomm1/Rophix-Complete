using Microsoft.Extensions.Hosting;

namespace Roblox.ConsulKV.Services;

public class KVRefreshHostedService : BackgroundService
{
    private readonly IConsulKVStore _store;
    private readonly TimeSpan _interval = TimeSpan.FromMinutes(1);

    public KVRefreshHostedService(IConsulKVStore store)
    {
        _store = store;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // tick once per minute
        using var timer = new PeriodicTimer(_interval);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try { await _store.RefreshAsync(stoppingToken); }
            catch { }
        }
    }
}
