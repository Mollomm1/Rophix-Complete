using Consul;
using System.Collections.Concurrent;
using System.Text;

namespace Roblox.ConsulKV;

public class ConsulKVStore : IConsulKVStore
{
    private readonly IConsulClient _consul;
    private readonly ConcurrentDictionary<string, string?> _cache = new(StringComparer.Ordinal);

    private readonly HashSet<string> _keys = new(StringComparer.Ordinal);
    private readonly HashSet<string> _prefixes = new(StringComparer.Ordinal);
    private readonly object _lock = new();

    public ConsulKVStore() : this(new ConsulClient()) { }
    public ConsulKVStore(IConsulClient consul)
    {
        _consul = consul;
    }

    public string? GetCached(string key)
    {
        _cache.TryGetValue(key, out var v);
        return v;
    }

    public bool TryGetCached(string key, out string? value)
    {
        return _cache.TryGetValue(key, out value);
    }

    public void Watch(string key)
    {
        lock (_lock) _keys.Add(key);
    }
    public void WatchPrefix(string prefix)
    {
        lock (_lock) _prefixes.Add(prefix);
    }
    public void Unwatch(string key)
    {
        lock (_lock) _keys.Remove(key);
        _cache.TryRemove(key, out _);
    }

    public async Task<string?> GetAsync(string key, CancellationToken ct = default)
    {
        // fast path
        if (_cache.TryGetValue(key, out var hit))
            return hit;

        // hit consul
        var res = await _consul.KV.Get(key, ct);
        var val = res.Response == null ? null : Encoding.UTF8.GetString(res.Response.Value ?? []);
        _cache[key] = val;

        lock (_lock) _keys.Add(key);
        return val;
    }

    public async Task<IReadOnlyDictionary<string, string>> ListAsync(string prefix, CancellationToken ct = default)
    {
        var res = await _consul.KV.List(prefix, ct);
        var dict = new Dictionary<string, string>(StringComparer.Ordinal);
        if (res.Response != null)
        {
            foreach (var kv in res.Response)
            {
                var v = Encoding.UTF8.GetString(kv.Value ?? []);
                dict[kv.Key] = v;
                _cache[kv.Key] = v;
            }
        }

        lock (_lock) _prefixes.Add(prefix);
        return dict;
    }

    public async Task PutAsync(string key, string value, CancellationToken ct = default)
    {
        // write thru
        var pair = new KVPair(key) { Value = Encoding.UTF8.GetBytes(value) };
        await _consul.KV.Put(pair, ct);
        _cache[key] = value;
        lock (_lock) _keys.Add(key);
    }

    public async Task DeleteAsync(string key, CancellationToken ct = default)
    {
        await _consul.KV.Delete(key, ct);
        _cache.TryRemove(key, out _);
        lock (_lock) _keys.Remove(key);
    }

    public async Task RefreshAsync(CancellationToken ct = default)
    {
        List<string> keys;
        List<string> prefixes;
        lock (_lock)
        {
            keys = _keys.ToList();
            prefixes = _prefixes.ToList();
        }

        // refresh all
        foreach (var k in keys)
        {
            if (ct.IsCancellationRequested) return;
            try
            {
                var res = await _consul.KV.Get(k, ct);
                if (res.Response == null)
                    _cache.TryRemove(k, out _);
                else
                    _cache[k] = Encoding.UTF8.GetString(res.Response.Value ?? []);
            }
            catch { }
        }

        foreach (var p in prefixes)
        {
            if (ct.IsCancellationRequested) return;
            try
            {
                var res = await _consul.KV.List(p, ct);
                if (res.Response != null)
                    foreach (var kv in res.Response)
                        _cache[kv.Key] = Encoding.UTF8.GetString(kv.Value ?? []);
            }
            catch { }
        }
    }
}
