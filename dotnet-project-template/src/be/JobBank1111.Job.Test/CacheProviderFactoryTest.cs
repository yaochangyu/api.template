using System.Text.Json;
using JobBank1111.Infrastructure.Caching;
using JobBank1111.Job.WebAPI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace JobBank1111.Job.Test;

public class CacheProviderFactoryTest
{
    private static ICacheProviderFactory CreateCacheProviderFactory()
    {
#if USE_REDIS
        Environment.SetEnvironmentVariable(nameof(SYS_REDIS_URL), "localhost:6379");
#endif
        Environment.SetEnvironmentVariable(nameof(DEFAULT_CACHE_EXPIRATION), "00:00:05");

        var configurationBuilder = new ConfigurationBuilder();
        configurationBuilder.AddEnvironmentVariables()
            ;
        var services = new ServiceCollection();
        var configuration = configurationBuilder.Build();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddCacheProviderFactory(configuration);
        var serviceProvider = services.BuildServiceProvider();
        return serviceProvider.GetRequiredService<ICacheProviderFactory>();
    }

#if USE_REDIS
    // Redis 案例已遷至 JobBank1111.Job.IntegrationTest/CacheProviderRedisTest.cs（Testcontainers，D7）
#endif
    // 單元測試專案維持無環境依賴

    [Fact]
    public async Task 寫讀快取資料_Json_Memory()
    {
        var cacheProviderFactory = CreateCacheProviderFactory();
#if USE_REDIS
        var cacheProvider = cacheProviderFactory.Create(CacheProviderType.Memory);
#else
        var cacheProvider = cacheProviderFactory.Create();
#endif

        var key = "Cache:Member:1";
        var expected = JsonSerializer.Serialize(new { Name = "小心肝" });
        await cacheProvider.SetAsync(key, expected);

        var result = await cacheProvider.GetAsync<string>(key);
        Assert.Equal(expected, result);
    }

    [Fact]
    public async Task 寫讀快取資料_String_Memory()
    {
        var cacheProviderFactory = CreateCacheProviderFactory();
#if USE_REDIS
        var cacheProvider = cacheProviderFactory.Create(CacheProviderType.Memory);
#else
        var cacheProvider = cacheProviderFactory.Create();
#endif

        var key = "Cache:Member:2";
        var expected = "小心肝";
        await cacheProvider.SetAsync(key, expected);

        var result = await cacheProvider.GetAsync<string>(key);
        Assert.Equal(expected, result);
    }
}