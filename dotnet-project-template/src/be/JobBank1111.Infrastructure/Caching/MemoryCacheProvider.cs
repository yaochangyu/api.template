using Microsoft.Extensions.Caching.Memory;

namespace JobBank1111.Infrastructure.Caching;

public class MemoryCacheProvider : ICacheProvider
{
    private readonly IMemoryCache _memoryCache;
    private readonly CacheProviderOptions _options;

    public MemoryCacheProvider(IMemoryCache memoryCache,
                               CacheProviderOptions? options = null)
    {
        this._memoryCache = memoryCache;
        this._options = options ?? new CacheProviderOptions();
    }

    public Task<T?> GetAsync<T>(string key, CancellationToken cancel = default)
    {
        this._memoryCache.TryGetValue(key, out T? value);
        return Task.FromResult(value);
    }

    public Task SetAsync<T>(string key,
                            T value,
                            CacheProviderOptions options,
                            CancellationToken cancel = default)
    {
        var cacheOptions = new MemoryCacheEntryOptions();

        if (options.SlidingExpiration.HasValue)
        {
            cacheOptions.SetSlidingExpiration(options.SlidingExpiration.Value);
        }

        if (options.AbsoluteExpiration.HasValue)
        {
            cacheOptions.SetAbsoluteExpiration(options.AbsoluteExpiration.Value);
        }

        this._memoryCache.Set(key, value, cacheOptions);
        return Task.CompletedTask;
    }

    public Task SetAsync<T>(string key,
                            T value,
                            CancellationToken cancel = default)
    {
        return this.SetAsync(key, value, this._options, cancel);
    }

    public Task RemoveAsync(string key, CancellationToken cancel = default)
    {
        this._memoryCache.Remove(key);
        return Task.CompletedTask;
    }

    public Task<bool> ExistsAsync(string key, CancellationToken cancel = default)
    {
        return Task.FromResult(this._memoryCache.TryGetValue(key, out _));
    }
}
