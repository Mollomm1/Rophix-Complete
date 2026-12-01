namespace Roblox.ConsulKV;

public interface IConsulKVStore
{
    string? GetCached(string key);
    bool TryGetCached(string key, out string? value);

    Task<string?> GetAsync(string key, CancellationToken ct = default);
    Task<IReadOnlyDictionary<string, string>> ListAsync(string prefix, CancellationToken ct = default);

    Task PutAsync(string key, string value, CancellationToken ct = default);
    Task DeleteAsync(string key, CancellationToken ct = default);

    void Watch(string key);
    void WatchPrefix(string prefix);
    void Unwatch(string key);
    Task RefreshAsync(CancellationToken ct = default);
}
