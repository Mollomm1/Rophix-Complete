using Microsoft.Extensions.DependencyInjection;
using Roblox.ConsulKV.Services;

namespace Roblox.ConsulKV.Extensions;

public static class KVServiceCollectionExtensions
{
    public static IServiceCollection AddConsulKV(this IServiceCollection services)
    {
        services.AddSingleton<IConsulKVStore, ConsulKVStore>();
        services.AddHostedService<KVRefreshHostedService>();
        return services;
    }
}
