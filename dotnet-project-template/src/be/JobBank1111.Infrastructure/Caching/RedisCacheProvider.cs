#if USE_REDIS
using System.Text.Json;
using Microsoft.Extensions.Caching.Distributed;

namespace JobBank1111.Infrastructure.Caching;

public class RedisCacheProvider : ICacheProvider
{
    private readonly IDistributedCache _distributedCache;
    private readonly CacheProviderOptions _options;

    public RedisCacheProvider(IDistributedCache distributedCache,
                              CacheProviderOptions? options = null)
    {
        this._distributedCache = distributedCache;
        this._options = options ?? new CacheProviderOptions();
    }

    public async Task<T?> GetAsync<T>(string key, CancellationToken cancel = default)
    {
        var jsonData = await this._distributedCache.GetStringAsync(key, cancel);
        if (string.IsNullOrEmpty(jsonData))
        {
            return default;
        }

        return JsonSerializer.Deserialize<T>(jsonData);
    }

    public async Task SetAsync<T>(string key,
                                  T value,
                                  CacheProviderOptions options,
                                  CancellationToken cancel = default)
    {
        var distributedOptions = new DistributedCacheEntryOptions();

        if (options.SlidingExpiration.HasValue)
        {
            distributedOptions.SetSlidingExpiration(options.SlidingExpiration.Value);
        }

        if (options.AbsoluteExpiration.HasValue)
        {
            distributedOptions.SetAbsoluteExpiration(options.AbsoluteExpiration.Value);
        }

        var jsonData = JsonSerializer.Serialize(value);
        await this._distributedCache.SetStringAsync(key, jsonData, distributedOptions, cancel);
    }

    public Task SetAsync<T>(string key,
                            T value,
                            CancellationToken cancel = default)
    {
        return this.SetAsync(key, value, this._options, cancel);
    }

    public async Task RemoveAsync(string key, CancellationToken cancel = default)
    {
        await this._distributedCache.RemoveAsync(key, cancel);
    }

    public async Task<bool> ExistsAsync(string key, CancellationToken cancel = default)
    {
        var value = await this._distributedCache.GetStringAsync(key, cancel);
        return !string.IsNullOrEmpty(value);
    }
}
#endif
