using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Caching.StackExchangeRedis;
using Microsoft.Extensions.DependencyInjection;
using Reqnroll;

namespace JobBank1111.Job.WebAPI.IntegrationTest._03_Quickstart;

[Binding]
public class 健康檢查Step : Steps
{
    private const string UnreachableDb =
        "Server=127.0.0.1,1;Database=SecretMemberDb;User Id=sa;Password=SecretDbPass_9527;TrustServerCertificate=True;Connect Timeout=1;";

    private const string UnreachableRedis =
        "127.0.0.1:1,password=SecretRedisPass_9527,abortConnect=false,connectTimeout=500,asyncTimeout=500";

    private readonly List<IDisposable> _disposables = [];

    [AfterScenario("health")]
    public void DisposeIsolatedServers()
    {
        foreach (var disposable in _disposables)
        {
            disposable.Dispose();
        }

        _disposables.Clear();
    }

    [Given(@"測試伺服器連不上資料庫")]
    public void Given測試伺服器連不上資料庫()
    {
        CreateIsolatedClient(new Dictionary<string, string>
        {
            [nameof(SYS_DATABASE_CONNECTION_STRING)] = UnreachableDb
        });
    }

    [Given(@"測試伺服器健康檢查連不上 Redis")]
    public void Given測試伺服器健康檢查連不上Redis()
    {
        CreateIsolatedClient(
            new Dictionary<string, string>
            {
                [nameof(SYS_REDIS_URL)] = UnreachableRedis
            },
            services => services.PostConfigure<RedisCacheOptions>(options =>
                options.Configuration = UnreachableRedis));
    }

    [Given(@"測試伺服器同時連不上資料庫與 Redis")]
    public void Given測試伺服器同時連不上資料庫與Redis()
    {
        CreateIsolatedClient(
            new Dictionary<string, string>
            {
                [nameof(SYS_DATABASE_CONNECTION_STRING)] = UnreachableDb,
                [nameof(SYS_REDIS_URL)] = UnreachableRedis
            },
            services => services.PostConfigure<RedisCacheOptions>(options =>
                options.Configuration = UnreachableRedis));
    }

    private void CreateIsolatedClient(
        IReadOnlyDictionary<string, string> overrides,
        Action<IServiceCollection>? configureServices = null)
    {
        var originals = overrides.Keys.ToDictionary(
            key => key,
            key => Environment.GetEnvironmentVariable(key));

        try
        {
            foreach (var (key, value) in overrides)
            {
                Environment.SetEnvironmentVariable(key, value);
            }

            // 在環境變數生效期間先實例化，避免延遲解析時讀到已還原的值
            var dbEnv = overrides.ContainsKey(nameof(SYS_DATABASE_CONNECTION_STRING))
                ? new SYS_DATABASE_CONNECTION_STRING()
                : null;
            var redisEnv = overrides.ContainsKey(nameof(SYS_REDIS_URL))
                ? new SYS_REDIS_URL()
                : null;

            var server = new TestServer(this.ScenarioContext.GetUtcNow()!.Value, this.ScenarioContext.GetUserId()!)
                .WithWebHostBuilder(builder =>
                {
                    foreach (var (key, value) in overrides)
                    {
                        builder.UseSetting(key, value);
                    }

                    builder.ConfigureTestServices(services =>
                    {
                        if (dbEnv != null)
                        {
                            services.AddSingleton(dbEnv);
                        }

                        if (redisEnv != null)
                        {
                            services.AddSingleton(redisEnv);
                        }

                        configureServices?.Invoke(services);
                    });
                });

            _disposables.Add(server);
            this.ScenarioContext.SetHttpClient(server.CreateClient());
            this.ScenarioContext.SetServiceProvider(server.Services);
        }
        finally
        {
            foreach (var (key, originalValue) in originals)
            {
                Environment.SetEnvironmentVariable(key, originalValue);
            }
        }
    }
}
