namespace JobBank1111.Infrastructure.Caching;

public interface ICacheProvider
{
    Task<bool> ExistsAsync(string key, CancellationToken cancel = default);

    Task<T?> GetAsync<T>(string key, CancellationToken cancel = default);

    Task RemoveAsync(string key, CancellationToken cancel = default);

    Task SetAsync<T>(string key,
                     T value,
                     CacheProviderOptions options,
                     CancellationToken cancel = default);

    Task SetAsync<T>(string key,
                     T value,
                     CancellationToken cancel = default);
}
