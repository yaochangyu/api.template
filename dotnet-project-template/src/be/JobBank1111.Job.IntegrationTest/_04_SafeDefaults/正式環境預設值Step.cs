using FluentAssertions;
using JobBank1111.Infrastructure;
using JobBank1111.Infrastructure.TraceContext;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Reqnroll;
using Serilog.Core;

namespace JobBank1111.Job.WebAPI.IntegrationTest._04_SafeDefaults;

[Binding]
public class 正式環境預設值Step : Steps
{
    private const string ProdSinkKey = "ProdInMemoryLogSink";
    private const string CapturedTraceIdsKey = "CapturedTraceIds";
    private const string ProdFactoryKey = "ProdFactory";

    [Given(@"初始化已登入的正式環境伺服器")]
    public void Given初始化已登入的正式環境伺服器()
    {
        CreateAuthenticatedProductionFactory(_ => { });
    }

    [Given(@"初始化已登入且附帶記憶體日誌的正式環境伺服器")]
    public void Given初始化已登入且附帶記憶體日誌的正式環境伺服器()
    {
        var sink = new InMemoryLogSink();
        this.ScenarioContext.Set(sink, ProdSinkKey);
        CreateAuthenticatedProductionFactory(services =>
        {
            services.AddSingleton<ILogEventSink>(sink);
        });
    }

    [Given(@"初始化已登入且會拋出未處理例外的正式環境伺服器")]
    public void Given初始化已登入且會拋出未處理例外的正式環境伺服器()
    {
        CreateAuthenticatedProductionFactory(services =>
        {
            services.AddScoped<IUuidProvider, SensitiveThrowingUuidProvider>();
        });
    }

    [Given(@"初始化開發環境伺服器")]
    public void Given初始化開發環境伺服器()
    {
        var rawFactory = this.ScenarioContext.TrackDisposable(new WebApplicationFactory<Program>());
        var factory = this.ScenarioContext.TrackDisposable(
            rawFactory.WithWebHostBuilder(builder => builder.UseEnvironment("Development")));
        var client = this.ScenarioContext.TrackDisposable(factory.CreateClient());
        this.ScenarioContext.SetTestServer(factory);
        this.ScenarioContext.SetHttpClient(client);
        this.ScenarioContext.SetServiceProvider(factory.Services);
    }

    [Given(@"初始化未登入的測試伺服器")]
    public void Given初始化未登入的測試伺服器()
    {
        // 使用未設定假登入的伺服器測試 401 回應是否帶有 TraceId
        var rawFactory = this.ScenarioContext.TrackDisposable(new WebApplicationFactory<Program>());
        var factory = this.ScenarioContext.TrackDisposable(
            rawFactory.WithWebHostBuilder(builder => builder.UseEnvironment("Production")));
        var client = this.ScenarioContext.TrackDisposable(factory.CreateClient());
        this.ScenarioContext.SetTestServer(factory);
        this.ScenarioContext.SetHttpClient(client);
        this.ScenarioContext.SetServiceProvider(factory.Services);
    }

    [Given(@"初始化未登入且附帶記憶體日誌的正式環境伺服器")]
    public void Given初始化未登入且附帶記憶體日誌的正式環境伺服器()
    {
        var sink = new InMemoryLogSink();
        this.ScenarioContext.Set(sink, ProdSinkKey);
        var rawFactory = this.ScenarioContext.TrackDisposable(new WebApplicationFactory<Program>());
        var factory = this.ScenarioContext.TrackDisposable(
            rawFactory.WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment("Production");
                builder.ConfigureTestServices(services => services.AddSingleton<ILogEventSink>(sink));
            }));
        var client = this.ScenarioContext.TrackDisposable(factory.CreateClient());
        this.ScenarioContext.SetTestServer(factory);
        this.ScenarioContext.SetHttpClient(client);
        this.ScenarioContext.SetServiceProvider(factory.Services);
    }

    [Given(@"初始化已登入且會拋出未處理例外並附帶記憶體日誌的正式環境伺服器")]
    public void Given初始化已登入且會拋出未處理例外並附帶記憶體日誌的正式環境伺服器()
    {
        var sink = new InMemoryLogSink();
        this.ScenarioContext.Set(sink, ProdSinkKey);
        CreateAuthenticatedProductionFactory(services =>
        {
            services.AddSingleton<ILogEventSink>(sink);
            services.AddScoped<IUuidProvider, SensitiveThrowingUuidProvider>();
        });
    }

    [Given(@"已準備不合法的 x-trace-id ""(.*)""")]
    public void Given已準備不合法的TraceId(string kind)
    {
        var value = kind switch
        {
            "過長" => new string('a', 129),
            "非ASCII" => "中文trace",
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null)
        };
        this.ScenarioContext.AddHttpHeader(SysHeaderNames.TraceId, value);
    }

    [Given(@"SYS_SEQ_URL 未設定並啟動正式環境伺服器")]
    public void GivenSysSeqUrl未設定並啟動正式環境伺服器()
    {
        CreateSeqTestFactory(null);
    }

    [Given(@"SYS_SEQ_URL 設定為 ""(.*)"" 並啟動正式環境伺服器")]
    public void GivenSysSeqUrl設定為並啟動正式環境伺服器(string seqUrl)
    {
        CreateSeqTestFactory(seqUrl);
    }

    private void CreateSeqTestFactory(string? seqUrl)
    {
        var originalSeqUrl = Environment.GetEnvironmentVariable("SYS_SEQ_URL");
        try
        {
            Environment.SetEnvironmentVariable("SYS_SEQ_URL", seqUrl);
            var rawFactory = this.ScenarioContext.TrackDisposable(new WebApplicationFactory<Program>());
            var factory = this.ScenarioContext.TrackDisposable(
                rawFactory.WithWebHostBuilder(builder =>
                {
                    builder.UseEnvironment("Production");
                    builder.UseSetting("SYS_SEQ_URL", seqUrl ?? "");
                }));
            this.ScenarioContext.Set(factory, ProdFactoryKey);
            // 觸發 Host 建立
            _ = factory.Services;
        }
        finally
        {
            Environment.SetEnvironmentVariable("SYS_SEQ_URL", originalSeqUrl);
        }
    }

    [When(@"以同一 externalApi 用戶端依序以 TraceId ""(.*)"" 與 ""(.*)"" 發送請求")]
    public async Task When以同一ExternalApi用戶端依序發送請求(string traceId1, string traceId2)
    {
        var capturingHandler = this.ScenarioContext.TrackDisposable(new CapturingPrimaryHandler());
        var rawFactory = this.ScenarioContext.TrackDisposable(new WebApplicationFactory<Program>());
        var factory = this.ScenarioContext.TrackDisposable(
            rawFactory.WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment("Testing");
                builder.ConfigureTestServices(services =>
                {
                    services.AddHttpClient("externalApi")
                        .ConfigurePrimaryHttpMessageHandler(() => capturingHandler);
                });
            }));

        using var scope = factory.Services.CreateScope();
        var setter = scope.ServiceProvider.GetRequiredService<IContextSetter<TraceContext>>();
        var httpClientFactory = scope.ServiceProvider.GetRequiredService<IHttpClientFactory>();
        var client = this.ScenarioContext.TrackDisposable(httpClientFactory.CreateClient("externalApi"));

        setter.Set(new TraceContext { TraceId = traceId1, UserId = "yao" });
        await client.GetAsync("/ping");

        setter.Set(new TraceContext { TraceId = traceId2, UserId = "yao" });
        await client.GetAsync("/ping");

        this.ScenarioContext.Set(capturingHandler.CapturedTraceIds, CapturedTraceIdsKey);
    }

    [Then(@"externalApi 實際送出的兩次請求應分別帶出 x-trace-id ""(.*)"" 與 ""(.*)""")]
    public void ThenExternalApi實際送出的兩次請求應分別帶出TraceId(string expected1, string expected2)
    {
        var captured = this.ScenarioContext.Get<List<string[]>>(CapturedTraceIdsKey);
        captured.Should().HaveCount(2);
        captured[0].Should().Equal(expected1);
        captured[1].Should().Equal(expected2);
    }

    [Then(@"回應標頭 ""(.*)"" 應等於 ""(.*)""")]
    public void Then回應標頭應等於(string headerName, string expectedValue)
    {
        var response = this.ScenarioContext.GetHttpResponse()
            ?? throw new InvalidOperationException("HttpResponse 尚未設定");
        response.Headers.TryGetValues(headerName, out var values).Should().BeTrue($"回應標頭缺少 {headerName}");
        values.Should().Equal(expectedValue);
    }

    [Then(@"正式環境錯誤回應應保留非空 TraceId")]
    public void Then正式環境錯誤回應應保留非空TraceId()
    {
        var traceId = this.ScenarioContext.GetJsonNode()["traceId"]?.GetValue<string>();
        traceId.Should().NotBeNullOrWhiteSpace();
    }

    [Then(@"正式環境記憶體日誌應包含 EF Core SQL 指令日誌與 Serilog 請求日誌")]
    public async Task Then正式環境記憶體日誌應包含Sql與請求日誌()
    {
        var events = await this.ScenarioContext.Get<InMemoryLogSink>(ProdSinkKey).WaitForRequestLogAsync();
        events.Any(e =>
            e.Properties.TryGetValue("SourceContext", out var sc)
            && sc.ToString().Contains("Microsoft.EntityFrameworkCore.Database.Command", StringComparison.Ordinal)
            && e.RenderMessage().Contains("Executed DbCommand", StringComparison.Ordinal))
            .Should().BeTrue("應收到 EF Core SQL 指令日誌，避免因最低等級過濾造成假綠");

        events.Any(InMemoryLogSink.IsRequestLog)
            .Should().BeTrue("應收到 Serilog 請求日誌");
    }

    [Then(@"正式環境記憶體日誌應包含 Serilog 請求日誌")]
    public async Task Then正式環境記憶體日誌應包含Serilog請求日誌()
    {
        var events = await this.ScenarioContext.Get<InMemoryLogSink>(ProdSinkKey).WaitForRequestLogAsync();
        events.Any(InMemoryLogSink.IsRequestLog)
            .Should().BeTrue("應收到 Serilog 請求日誌");
    }

    [Then(@"正式環境記憶體日誌應包含 TraceId 為 ""(.*)"" 且狀態碼為 (\d+) 的 Serilog 請求日誌")]
    public async Task Then正式環境記憶體日誌應包含TraceId與狀態碼的Serilog請求日誌(string traceId, int statusCode)
    {
        var events = await this.ScenarioContext.Get<InMemoryLogSink>(ProdSinkKey).WaitForRequestLogAsync();
        // 失敗訊息只列這兩個欄位，不帶出請求內容
        var actual = string.Join("；", events.Where(InMemoryLogSink.IsRequestLog).Select(e =>
            $"TraceId={e.Properties.GetValueOrDefault("TraceId")}, StatusCode={e.Properties.GetValueOrDefault("StatusCode")}"));
        events.Any(e =>
            InMemoryLogSink.IsRequestLog(e)
            && e.Properties.GetValueOrDefault("TraceId") is Serilog.Events.ScalarValue { Value: string actualTraceId }
            && actualTraceId == traceId
            && e.Properties.GetValueOrDefault("StatusCode") is Serilog.Events.ScalarValue { Value: int actualStatusCode }
            && actualStatusCode == statusCode)
            .Should().BeTrue("應收到 TraceId={0} 且狀態碼 {1} 的 Serilog 請求日誌，實際收到 {2}", traceId, statusCode, actual);
    }

    [Then(@"正式環境記憶體日誌中 Error 等級記錄應包含 ""(.*)""")]
    public async Task Then正式環境記憶體日誌中Error等級記錄應包含(string expected)
    {
        var events = await this.ScenarioContext.Get<InMemoryLogSink>(ProdSinkKey).WaitForRequestLogAsync();
        events.Any(e =>
            e.Level == Serilog.Events.LogEventLevel.Error
            && InMemoryLogSink.FormatEventText(e).Contains(expected, StringComparison.Ordinal))
            .Should().BeTrue($"Error 日誌應包含 {expected}");
    }

    [Then(@"回應標頭 ""(.*)"" 不應包含不合法的 x-trace-id ""(.*)""")]
    public void Then回應標頭不應包含不合法的TraceId(string headerName, string kind)
    {
        var response = this.ScenarioContext.GetHttpResponse()
            ?? throw new InvalidOperationException("HttpResponse 尚未設定");
        response.Headers.TryGetValues(headerName, out var values).Should().BeTrue($"回應標頭缺少 {headerName}");
        var actual = values!.Single();
        actual.Should().NotBeNullOrWhiteSpace();
        if (kind == "過長")
        {
            actual.Length.Should().BeLessThanOrEqualTo(128);
        }
        else if (kind == "非ASCII")
        {
            actual.Should().NotBe("中文trace");
        }
        else
        {
            throw new ArgumentOutOfRangeException(nameof(kind), kind, "未知的不合法種類");
        }
    }

    [Then(@"預期回傳內容中路徑 ""(.*)"" 的""字串等於"" 回應標頭 ""(.*)""")]
    public void Then預期回傳內容中路徑的字串等於回應標頭(string path, string headerName)
    {
        var response = this.ScenarioContext.GetHttpResponse()
            ?? throw new InvalidOperationException("HttpResponse 尚未設定");
        var expected = response.Headers.GetValues(headerName).Single();
        var actual = Json.Path.JsonPath.Parse(path).Evaluate(this.ScenarioContext.GetJsonNode()).Matches.Single().Value?.GetValue<string>();
        actual.Should().Be(expected);
    }

    [Then(@"正式環境記憶體日誌不應包含 ""(.*)""")]
    public async Task Then正式環境記憶體日誌不應包含(string forbidden)
    {
        var events = await this.ScenarioContext.Get<InMemoryLogSink>(ProdSinkKey).WaitForRequestLogAsync();
        foreach (var logEvent in events)
        {
            InMemoryLogSink.FormatEventText(logEvent).Should().NotContain(forbidden);
        }
    }

    [Then(@"正式環境不應註冊 Seq 日誌接收器")]
    public void Then正式環境不應註冊Seq日誌接收器()
    {
        var factory = this.ScenarioContext.Get<WebApplicationFactory<Program>>(ProdFactoryKey);
        var serilogLogger = factory.Services.GetRequiredService<Serilog.ILogger>();
        // 透過反射檢查 Serilog Logger 的內部 sink 樹是否包含 SeqSink
        var hasSeqSink = ContainsSeqSink(serilogLogger, new HashSet<object>(ReferenceEqualityComparer.Instance));
        hasSeqSink.Should().BeFalse("SYS_SEQ_URL 未設定時不應建立 Seq 連線");
    }

    [Then(@"正式環境應註冊 Seq 日誌接收器")]
    public void Then正式環境應註冊Seq日誌接收器()
    {
        var factory = this.ScenarioContext.Get<WebApplicationFactory<Program>>(ProdFactoryKey);
        var serilogLogger = factory.Services.GetRequiredService<Serilog.ILogger>();
        var hasSeqSink = ContainsSeqSink(serilogLogger, new HashSet<object>(ReferenceEqualityComparer.Instance));
        hasSeqSink.Should().BeTrue("SYS_SEQ_URL 有設定時應註冊 Seq 接收器");
    }

    private void CreateAuthenticatedProductionFactory(Action<IServiceCollection> configureTestServices)
    {
        var rawFactory = this.ScenarioContext.TrackDisposable(new WebApplicationFactory<Program>());
        var factory = this.ScenarioContext.TrackDisposable(
            rawFactory.WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment("Production");
                builder.ConfigureTestServices(services =>
                {
                    services.AddSingleton<IStartupFilter>(new TestAuthStartupFilter("yao"));
                    configureTestServices(services);
                });
            }));
        var client = this.ScenarioContext.TrackDisposable(factory.CreateClient());
        this.ScenarioContext.SetTestServer(factory);
        this.ScenarioContext.SetHttpClient(client);
        this.ScenarioContext.SetServiceProvider(factory.Services);
    }

    private sealed class CapturingPrimaryHandler : HttpMessageHandler
    {
        public List<string[]> CapturedTraceIds { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var values = request.Headers.TryGetValues(SysHeaderNames.TraceId, out var v)
                ? v.ToArray()
                : [];
            CapturedTraceIds.Add(values);
            return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK));
        }
    }

    private static bool ContainsSeqSink(object? instance, HashSet<object> visited, int depth = 0)
    {
        if (instance == null || depth > 20 || !visited.Add(instance))
        {
            return false;
        }

        var type = instance.GetType();
        if (type.Namespace?.StartsWith("Serilog.Sinks.Seq", StringComparison.Ordinal) == true)
        {
            return true;
        }

        if (instance is System.Collections.IEnumerable enumerable && instance is not string)
        {
            foreach (var item in enumerable)
            {
                if (ContainsSeqSink(item, visited, depth + 1))
                {
                    return true;
                }
            }
        }

        var flags = System.Reflection.BindingFlags.Instance
                    | System.Reflection.BindingFlags.NonPublic
                    | System.Reflection.BindingFlags.Public;
        foreach (var field in type.GetFields(flags))
        {
            var fieldType = field.FieldType;
            if (fieldType.IsPrimitive || fieldType.IsEnum || fieldType == typeof(string)
                || typeof(System.Reflection.MemberInfo).IsAssignableFrom(fieldType)
                || typeof(Delegate).IsAssignableFrom(fieldType))
            {
                continue;
            }

            if (ContainsSeqSink(field.GetValue(instance), visited, depth + 1))
            {
                return true;
            }
        }

        return false;
    }

    private sealed class SensitiveThrowingUuidProvider : IUuidProvider
    {
        public string NewId() => throw new InvalidOperationException("敏感內部例外訊息：Server=prod-db;Password=secret");
    }
}
