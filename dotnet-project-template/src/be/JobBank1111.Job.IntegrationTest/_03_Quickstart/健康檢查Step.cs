using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text.Json.Nodes;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
#if USE_REDIS
using Microsoft.Extensions.Caching.StackExchangeRedis;
#endif
using Microsoft.Extensions.DependencyInjection;
using Reqnroll;

namespace JobBank1111.Job.WebAPI.IntegrationTest._03_Quickstart;

[Binding]
public class 健康檢查Step : Steps
{
#if USE_POSTGRES
    private const string DbCheckKey = "postgres";
    private const string UnreachableDb =
        "Host=127.0.0.1;Port=1;Database=SecretDbName;Username=postgres;Password=SecretDbPass_9527;Timeout=1;";
#else
    private const string DbCheckKey = "sqlserver";
    private const string UnreachableDb =
        "Server=127.0.0.1,1;Database=SecretDbName;User Id=sa;Password=SecretDbPass_9527;TrustServerCertificate=True;Connect Timeout=1;";
#endif

#if USE_REDIS
    private const string UnreachableRedis =
        "127.0.0.1:1,password=SecretRedisPass_9527,abortConnect=false,connectTimeout=500,asyncTimeout=500";

#endif
    [Given(@"測試伺服器連不上資料庫")]
    public void Given測試伺服器連不上資料庫()
    {
        CreateIsolatedClient(new Dictionary<string, string>
        {
            [nameof(SYS_DATABASE_CONNECTION_STRING)] = UnreachableDb
        });
    }

    [Given(@"測試伺服器連向不回應的資料庫位址")]
    public void Given測試伺服器連向不回應的資料庫位址()
    {
        var blackholeServer = this.ScenarioContext.TrackDisposable(new SilentTcpServer());
        this.ScenarioContext.Set(blackholeServer);

#if USE_POSTGRES
        var connectionStringWithoutTimeout =
            $"Host=127.0.0.1;Port={blackholeServer.Port};Database=SecretDbName;Username=postgres;Password=SecretDbPass_9527;";

#else
        var connectionStringWithoutTimeout =
            $"Server=127.0.0.1,{blackholeServer.Port};Database=SecretDbName;User Id=sa;Password=SecretDbPass_9527;TrustServerCertificate=True;";

#endif
        CreateIsolatedClient(new Dictionary<string, string>
        {
            [nameof(SYS_DATABASE_CONNECTION_STRING)] = connectionStringWithoutTimeout
        });
    }

    [Given(@"開始收集未觀察的資料庫例外")]
    public void Given開始收集未觀察的資料庫例外()
    {
        var collector = this.ScenarioContext.TrackDisposable(new UnobservedDatabaseExceptionCollector());
        this.ScenarioContext.Set(collector);
    }

    [Then(@"預期不回應的資料庫位址在 ""(.*)"" 秒內沒有殘留連線")]
    public async Task Then預期不回應的資料庫位址在秒內沒有殘留連線(int seconds)
    {
        var server = this.ScenarioContext.Get<SilentTcpServer>();
        server.AcceptedCount.Should().BeGreaterThan(0);

        var stopwatch = Stopwatch.StartNew();
        while (server.OpenCount > 0 && stopwatch.Elapsed < TimeSpan.FromSeconds(seconds))
        {
            await Task.Delay(100);
        }

        server.OpenCount.Should().Be(0);
    }

    [Then(@"預期沒有未觀察的資料庫例外")]
    public void Then預期沒有未觀察的資料庫例外()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        this.ScenarioContext.Get<UnobservedDatabaseExceptionCollector>().Exceptions.Should().BeEmpty();
    }

    [When(@"於 ""(.*)"" 秒內完成 GET 請求至 ""(.*)""")]
    public async Task When於秒內完成GET請求至(int maxSeconds, string url)
    {
        var client = this.ScenarioContext.GetHttpClient();
        this.ScenarioContext.ClearLastResponse();
        var stopwatch = Stopwatch.StartNew();
        var httpResponse = await client.GetAsync(url);
        stopwatch.Stop();

        var responseBody = await httpResponse.Content.ReadAsStringAsync();
        this.ScenarioContext.SetHttpResponse(httpResponse);
        this.ScenarioContext.SetHttpResponseBody(responseBody);
        this.ScenarioContext.SetHttpStatusCode(httpResponse.StatusCode);
        if (!string.IsNullOrWhiteSpace(responseBody))
        {
            this.ScenarioContext.SetJsonNode(
                JsonNode.Parse(responseBody)
                ?? throw new InvalidOperationException("回應 JSON 不可為 null"));
        }

        stopwatch.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(maxSeconds));
    }

    [Then(@"預期資料庫健康檢查狀態為 ""(.*)""")]
    public void Then預期資料庫健康檢查狀態為(string expectedStatus)
    {
        var status = this.ScenarioContext.GetJsonNode()["checks"]?[DbCheckKey]?["status"]?.GetValue<string>();
        status.Should().Be(expectedStatus);
    }

    [Then(@"預期相依快取健康檢查狀態為 ""(.*)""")]
    public void Then預期相依快取健康檢查狀態為(string expectedStatus)
    {
#if USE_REDIS
        var status = this.ScenarioContext.GetJsonNode()["checks"]?["redis"]?["status"]?.GetValue<string>();
        status.Should().Be(expectedStatus);
#else
        _ = expectedStatus;
        this.ScenarioContext.GetJsonNode()["checks"]!.AsObject().Should().ContainSingle("只有資料庫需要健康檢查");
#endif
    }

#if USE_REDIS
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

#endif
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
#if USE_REDIS
            var redisEnv = overrides.ContainsKey(nameof(SYS_REDIS_URL))
                ? new SYS_REDIS_URL()
                : null;
#endif

            var rawServer = this.ScenarioContext.TrackDisposable(
                new TestServer(this.ScenarioContext.GetUtcNow()!.Value, this.ScenarioContext.GetUserId()!));
            var server = this.ScenarioContext.TrackDisposable(rawServer.WithWebHostBuilder(builder =>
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

#if USE_REDIS
                        if (redisEnv != null)
                        {
                            services.AddSingleton(redisEnv);
                        }

#endif
                        configureServices?.Invoke(services);
                    });
                }));

            var client = this.ScenarioContext.TrackDisposable(server.CreateClient());
            this.ScenarioContext.SetTestServer(server);
            this.ScenarioContext.SetHttpClient(client);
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

    private sealed class SilentTcpServer : IDisposable
    {
        private readonly TcpListener _listener;
        private readonly CancellationTokenSource _cts = new();
        private readonly List<TcpClient> _acceptedClients = [];
        private readonly object _gate = new();

        public SilentTcpServer()
        {
            _listener = new TcpListener(IPAddress.Loopback, 0);
            _listener.Start();
            Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
            _ = AcceptLoopAsync();
        }

        public int Port { get; }

        private int _acceptedCount;
        private int _openCount;

        public int AcceptedCount => Volatile.Read(ref _acceptedCount);

        public int OpenCount => Volatile.Read(ref _openCount);

        // 只讀不回應；讀到結尾或連線中斷代表用戶端已放掉這條連線
        private async Task DrainAsync(TcpClient client)
        {
            var buffer = new byte[1024];
            try
            {
                var stream = client.GetStream();
                while (await stream.ReadAsync(buffer, _cts.Token) > 0)
                {
                }
            }
            catch (Exception ex) when (ex is IOException or OperationCanceledException or ObjectDisposedException)
            {
            }

            Interlocked.Decrement(ref _openCount);
        }

        private async Task AcceptLoopAsync()
        {
            while (!_cts.IsCancellationRequested)
            {
                try
                {
                    var client = await _listener.AcceptTcpClientAsync(_cts.Token);
                    lock (_gate)
                    {
                        _acceptedClients.Add(client);
                    }

                    Interlocked.Increment(ref _acceptedCount);
                    Interlocked.Increment(ref _openCount);
                    _ = DrainAsync(client);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (ObjectDisposedException)
                {
                    break;
                }
                catch (SocketException)
                {
                    break;
                }
            }
        }

        public void Dispose()
        {
            _cts.Cancel();
            _listener.Stop();
            lock (_gate)
            {
                foreach (var client in _acceptedClients)
                {
                    client.Dispose();
                }

                _acceptedClients.Clear();
            }

            _cts.Dispose();
        }
    }

    private sealed class UnobservedDatabaseExceptionCollector : IDisposable
    {
        private readonly ConcurrentQueue<string> _exceptions = new();

        public UnobservedDatabaseExceptionCollector()
        {
            TaskScheduler.UnobservedTaskException += Collect;
        }

        public IReadOnlyCollection<string> Exceptions => _exceptions;

        public void Dispose() => TaskScheduler.UnobservedTaskException -= Collect;

        private void Collect(object? sender, UnobservedTaskExceptionEventArgs e)
        {
            var text = e.Exception.ToString();
#if USE_POSTGRES
            if (text.Contains("Npgsql", StringComparison.Ordinal))
#else
            if (text.Contains("SqlClient", StringComparison.Ordinal))
#endif
            {
                _exceptions.Enqueue(text);
            }
        }
    }
}
