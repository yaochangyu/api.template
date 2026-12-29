using System.Net;
using FluentAssertions;
using JobBank1111.Infrastructure;
using JobBank1111.Job.DB;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.DependencyInjection;
using Reqnroll;
using Serilog.Core;
using Serilog.Events;

namespace JobBank1111.Job.WebAPI.IntegrationTest._04_SafeDefaults;

[Binding]
public class 日誌與敏感資料Step : Steps
{
    private const string SinkKey = "InMemoryLogSink";
    private const string FactoryKey = "LogTestServerFactory";
    private const string CancelledStatusCodeKey = "CancelledStatusCode";

    [Given(@"初始化附帶記憶體日誌的測試伺服器")]
    public void Given初始化附帶記憶體日誌的測試伺服器(Table table)
    {
        var row = table.Rows.First();
        var now = TestAssistant.ToUtc(row["Now"]);
        var userId = row["UserId"];

        this.ScenarioContext.SetUtcNow(now);
        this.ScenarioContext.SetUserId(userId);

        var sink = new InMemoryLogSink();
        this.ScenarioContext.Set(sink, SinkKey);

        RebuildServer(now, userId, sink, _ => { });
    }

    [Given(@"附帶日誌的測試伺服器 Uuid 產生器會拋出非預期例外")]
    public void Given附帶日誌的測試伺服器Uuid產生器會拋出非預期例外()
    {
        var sink = this.ScenarioContext.Get<InMemoryLogSink>(SinkKey);
        sink.Clear();
        RebuildServer(
            this.ScenarioContext.GetUtcNow()!.Value,
            this.ScenarioContext.GetUserId()!,
            sink,
            services => services.AddScoped<IUuidProvider, ThrowingUuidProvider>());
    }

    [Given(@"附帶日誌的測試伺服器發生 Email 檢查後搶先寫入會員 ""(.*)""，Email 為 ""(.*)""")]
    public void Given附帶日誌的測試伺服器發生搶先寫入(string id, string email)
    {
        var sink = this.ScenarioContext.Get<InMemoryLogSink>(SinkKey);
        sink.Clear();
        var now = this.ScenarioContext.GetUtcNow()!.Value;
        var provider = new CompetingUuidProvider(() =>
        {
            // 使用獨立 DbContext（不掛測試伺服器的 ILoggerFactory），避免競爭者 SQL 寫入受測日誌 sink
            var options = new DbContextOptionsBuilder<MemberDbContext>()
#if USE_POSTGRES
                .UseNpgsql(Environment.GetEnvironmentVariable(nameof(SYS_DATABASE_CONNECTION_STRING)))
#else
                .UseSqlServer(Environment.GetEnvironmentVariable(nameof(SYS_DATABASE_CONNECTION_STRING)))
#endif
                .Options;
            using var dbContext = new MemberDbContext(options);
            dbContext.Members.Add(new DB.Member
            {
                Id = id,
                Email = email,
                Name = id,
                CreatedAt = now
            });
            dbContext.SaveChanges();
        });

        RebuildServer(
            now,
            this.ScenarioContext.GetUserId()!,
            sink,
            services => services.AddSingleton<IUuidProvider>(provider));
    }

    [When(@"調用端發送 ""(.*)"" 請求至 ""(.*)"" 並在伺服器處理期間取消連線")]
    public async Task When調用端發送請求並在伺服器處理期間取消連線(string method, string path)
    {
        var sink = this.ScenarioContext.Get<InMemoryLogSink>(SinkKey);
        sink.Clear();

        using var cts = new CancellationTokenSource();
        var rawFactory = this.ScenarioContext.TrackDisposable(
            new TestServer(this.ScenarioContext.GetUtcNow()!.Value, this.ScenarioContext.GetUserId()!));
        var factory = this.ScenarioContext.TrackDisposable(
            rawFactory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            {
                services.AddSingleton<ILogEventSink>(sink);
                services.AddSingleton<IDistributedCache>(new CancellingDistributedCache(cts));
            })));

        var httpContext = await factory.Server.SendAsync(ctx =>
        {
            ctx.Request.Method = method;
            ctx.Request.Path = path;
            ctx.RequestAborted = cts.Token;
        });

        this.ScenarioContext.Set(httpContext.Response.StatusCode, CancelledStatusCodeKey);
    }

    [When(@"調用端發送 ""(.*)"" 請求至 ""(.*)"" 並在伺服器處理期間發生非用戶端取消例外")]
    public async Task When調用端發送請求並在伺服器處理期間發生非用戶端取消例外(string method, string path)
    {
        var sink = this.ScenarioContext.Get<InMemoryLogSink>(SinkKey);
        sink.Clear();

        var rawFactory = this.ScenarioContext.TrackDisposable(
            new TestServer(this.ScenarioContext.GetUtcNow()!.Value, this.ScenarioContext.GetUserId()!));
        var factory = this.ScenarioContext.TrackDisposable(
            rawFactory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            {
                services.AddSingleton<ILogEventSink>(sink);
                services.AddSingleton<IDistributedCache>(new TimeoutThrowingDistributedCache());
            })));

        var httpContext = await factory.Server.SendAsync(ctx =>
        {
            ctx.Request.Method = method;
            ctx.Request.Path = path;
        });

        this.ScenarioContext.SetHttpStatusCode((HttpStatusCode)httpContext.Response.StatusCode);
    }

    [Then(@"用戶端取消後的伺服器狀態碼應為 ""(.*)""")]
    public void Then用戶端取消後的伺服器狀態碼應為(int expectedStatusCode)
    {
        var actual = this.ScenarioContext.Get<int>(CancelledStatusCodeKey);
        actual.Should().Be(expectedStatusCode);
    }

    [Given(@"清空記憶體日誌")]
    public void Given清空記憶體日誌()
    {
        var sink = this.ScenarioContext.Get<InMemoryLogSink>(SinkKey);
        sink.Clear();
    }

    [Then(@"記憶體日誌應包含 EF Core SQL 指令日誌與 Serilog 請求日誌")]
    public void Then記憶體日誌應包含Sql與請求日誌()
    {
        var sink = this.ScenarioContext.Get<InMemoryLogSink>(SinkKey);
        sink.Events.Any(e =>
            e.Properties.TryGetValue("SourceContext", out var sc)
            && sc.ToString().Contains("Microsoft.EntityFrameworkCore.Database.Command", StringComparison.Ordinal)
            && e.RenderMessage().Contains("Executed DbCommand", StringComparison.Ordinal))
            .Should().BeTrue("應收到 EF Core SQL 指令日誌，避免因最低等級過濾造成假綠");

        sink.Events.Any(e =>
            e.Properties.TryGetValue("SourceContext", out var sc)
            && sc.ToString().Contains("Serilog.AspNetCore.RequestLoggingMiddleware", StringComparison.Ordinal))
            .Should().BeTrue("應收到 Serilog 請求日誌");
    }

    [Then(@"記憶體日誌應包含 Serilog 請求日誌")]
    public void Then記憶體日誌應包含Serilog請求日誌()
    {
        var sink = this.ScenarioContext.Get<InMemoryLogSink>(SinkKey);
        sink.Events.Any(e =>
            e.Properties.TryGetValue("SourceContext", out var sc)
            && sc.ToString().Contains("Serilog.AspNetCore.RequestLoggingMiddleware", StringComparison.Ordinal))
            .Should().BeTrue("應收到 Serilog 請求日誌");
    }

    [Then(@"記憶體日誌至少應有 (\d+) 筆記錄")]
    public void Then記憶體日誌至少應有筆記錄(int minCount)
    {
        var sink = this.ScenarioContext.Get<InMemoryLogSink>(SinkKey);
        sink.Events.Count.Should().BeGreaterThanOrEqualTo(minCount);
    }

    [Then(@"記憶體日誌中 (.*) 等級記錄應恰好有 (\d+) 筆")]
    public void Then記憶體日誌中指定等級記錄應恰好有筆(string levelName, int expectedCount)
    {
        var level = Enum.Parse<LogEventLevel>(levelName, ignoreCase: true);
        var sink = this.ScenarioContext.Get<InMemoryLogSink>(SinkKey);
        var matched = sink.Events
            .Where(e => e.Level == level && !IsFrameworkHttpsRedirectWarning(e))
            .ToList();
        matched.Count.Should().Be(
            expectedCount,
            $"實際 {level} 日誌：\n" + string.Join("\n---\n", matched.Select(InMemoryLogSink.FormatEventText)));
    }

    [Then(@"該筆 Warning 日誌應包含 ""(.*)""")]
    public void Then該筆Warning日誌應包含(string expected)
    {
        var sink = this.ScenarioContext.Get<InMemoryLogSink>(SinkKey);
        var warning = sink.Events.Single(e => e.Level == LogEventLevel.Warning && !IsFrameworkHttpsRedirectWarning(e));
        InMemoryLogSink.FormatEventText(warning).Should().Contain(expected);
    }

    private static bool IsFrameworkHttpsRedirectWarning(LogEvent e)
    {
        return e.Level == LogEventLevel.Warning
               && e.Properties.TryGetValue("SourceContext", out var source)
               && source.ToString().Contains("HttpsRedirectionMiddleware", StringComparison.Ordinal);
    }

    [Then(@"所有記憶體日誌（含例外與屬性）不應包含 ""(.*)""")]
    public void Then所有記憶體日誌不應包含(string forbidden)
    {
        var sink = this.ScenarioContext.Get<InMemoryLogSink>(SinkKey);
        foreach (var logEvent in sink.Events)
        {
            var fullText = InMemoryLogSink.FormatEventText(logEvent);
            fullText.Should().NotContain(forbidden, $"日誌等級 {logEvent.Level} 洩漏了敏感資料：{forbidden}");
        }
    }

    private void RebuildServer(
        DateTimeOffset now,
        string userId,
        InMemoryLogSink sink,
        Action<IServiceCollection> configureServices)
    {
        var rawServer = this.ScenarioContext.TrackDisposable(new TestServer(now, userId));
        var server = this.ScenarioContext.TrackDisposable(
            rawServer.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            {
                services.AddSingleton<ILogEventSink>(sink);
                configureServices(services);
            })));
        var client = this.ScenarioContext.TrackDisposable(server.CreateClient());
        this.ScenarioContext.Set(server, FactoryKey);
        this.ScenarioContext.SetTestServer(server);
        this.ScenarioContext.SetHttpClient(client);
        this.ScenarioContext.SetServiceProvider(server.Services);
    }

    private sealed class ThrowingUuidProvider : IUuidProvider
    {
        public string NewId() => throw new NotSupportedException("非預期例外");
    }

    private sealed class CompetingUuidProvider(Action compete) : IUuidProvider
    {
        public string NewId()
        {
            compete();
            return Guid.NewGuid().ToString();
        }
    }

    private sealed class CancellingDistributedCache(CancellationTokenSource cts) : IDistributedCache
    {
        public byte[]? Get(string key) => throw new NotImplementedException();

        public Task<byte[]?> GetAsync(string key, CancellationToken token = default)
        {
            cts.Cancel();
            token.ThrowIfCancellationRequested();
            return Task.FromResult<byte[]?>(null);
        }

        public void Refresh(string key) { }
        public Task RefreshAsync(string key, CancellationToken token = default) => Task.CompletedTask;
        public void Remove(string key) { }
        public Task RemoveAsync(string key, CancellationToken token = default) => Task.CompletedTask;
        public void Set(string key, byte[] value, DistributedCacheEntryOptions options) { }
        public Task SetAsync(string key, byte[] value, DistributedCacheEntryOptions options, CancellationToken token = default) => Task.CompletedTask;
    }

    private sealed class TimeoutThrowingDistributedCache : IDistributedCache
    {
        public byte[]? Get(string key) => throw new NotImplementedException();

        public Task<byte[]?> GetAsync(string key, CancellationToken token = default)
        {
            throw new OperationCanceledException("模擬下游逾時");
        }

        public void Refresh(string key) { }
        public Task RefreshAsync(string key, CancellationToken token = default) => Task.CompletedTask;
        public void Remove(string key) { }
        public Task RemoveAsync(string key, CancellationToken token = default) => Task.CompletedTask;
        public void Set(string key, byte[] value, DistributedCacheEntryOptions options) { }
        public Task SetAsync(string key, byte[] value, DistributedCacheEntryOptions options, CancellationToken token = default) => Task.CompletedTask;
    }
}
