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
    private const string ExternalClientKey = "ExternalApiClient";
    private const string ProdFactoryKey = "ProdFactory";

    private readonly List<IDisposable> _disposables = [];

    [AfterScenario("production", "safe-defaults")]
    public void Cleanup()
    {
        foreach (var disposable in _disposables)
        {
            disposable.Dispose();
        }

        _disposables.Clear();
    }

    [Given(@"初始化正式環境伺服器")]
    public void Given初始化正式環境伺服器()
    {
        CreateProductionFactory(_ => { });
    }

    [Given(@"初始化附帶記憶體日誌的正式環境伺服器")]
    public void Given初始化附帶記憶體日誌的正式環境伺服器()
    {
        var sink = new InMemoryLogSink();
        this.ScenarioContext.Set(sink, ProdSinkKey);
        CreateProductionFactory(services =>
        {
            services.AddSingleton<ILogEventSink>(sink);
        });
    }

    [Given(@"初始化會拋出未處理例外的正式環境伺服器")]
    public void Given初始化會拋出未處理例外的正式環境伺服器()
    {
        CreateProductionFactory(services =>
        {
            services.AddScoped<IUuidProvider, SensitiveThrowingUuidProvider>();
        });
    }

    [Given(@"初始化未登入的測試伺服器")]
    public void Given初始化未登入的測試伺服器()
    {
        // 使用未設定假登入的伺服器測試 401 回應是否帶有 TraceId
        var factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder => builder.UseEnvironment("Production"));
        _disposables.Add(factory);
        this.ScenarioContext.SetHttpClient(factory.CreateClient());
        this.ScenarioContext.SetServiceProvider(factory.Services);
    }

    [Given(@"SYS_SEQ_URL 未設定並啟動正式環境伺服器")]
    public void GivenSysSeqUrl未設定並啟動正式環境伺服器()
    {
        var originalSeqUrl = Environment.GetEnvironmentVariable("SYS_SEQ_URL");
        try
        {
            Environment.SetEnvironmentVariable("SYS_SEQ_URL", null);
            var factory = new WebApplicationFactory<Program>()
                .WithWebHostBuilder(builder =>
                {
                    builder.UseEnvironment("Production");
                    builder.UseSetting("SYS_SEQ_URL", "");
                });
            _disposables.Add(factory);
            this.ScenarioContext.Set(factory, ProdFactoryKey);
            // 觸發 Host 建立
            _ = factory.Services;
        }
        finally
        {
            Environment.SetEnvironmentVariable("SYS_SEQ_URL", originalSeqUrl);
        }
    }

    [When(@"以 TraceId ""(.*)"" 建立 externalApi 用戶端")]
    public void When以TraceId建立externalApi用戶端(string traceId)
    {
        using var scope = this.ScenarioContext.GetServiceProvider().CreateScope();
        var setter = scope.ServiceProvider.GetRequiredService<IContextSetter<TraceContext>>();
        setter.Set(new TraceContext { TraceId = traceId, UserId = "yao" });

        var httpClientFactory = scope.ServiceProvider.GetRequiredService<IHttpClientFactory>();
        var client = httpClientFactory.CreateClient("externalApi");
        this.ScenarioContext.Set(client, ExternalClientKey);
    }

    [Then(@"externalApi 用戶端預設標頭應包含 x-trace-id ""(.*)""")]
    public void ThenExternalApi用戶端預設標頭應包含TraceId(string expectedTraceId)
    {
        var client = this.ScenarioContext.Get<HttpClient>(ExternalClientKey);
        client.DefaultRequestHeaders.TryGetValues(SysHeaderNames.TraceId, out var values).Should().BeTrue();
        values.Should().Contain(expectedTraceId);
    }

    [Then(@"回應標頭 ""(.*)"" 應等於 ""(.*)""")]
    public void Then回應標頭應等於(string headerName, string expectedValue)
    {
        var response = this.ScenarioContext.GetHttpResponse();
        response.Headers.TryGetValues(headerName, out var values).Should().BeTrue($"回應標頭缺少 {headerName}");
        values.Should().Contain(expectedValue);
    }

    [Then(@"正式環境錯誤回應應保留非空 TraceId")]
    public void Then正式環境錯誤回應應保留非空TraceId()
    {
        var traceId = this.ScenarioContext.GetJsonNode()["traceId"]?.GetValue<string>();
        traceId.Should().NotBeNullOrWhiteSpace();
    }

    [Then(@"正式環境記憶體日誌不應包含 ""(.*)""")]
    public void Then正式環境記憶體日誌不應包含(string forbidden)
    {
        var sink = this.ScenarioContext.Get<InMemoryLogSink>(ProdSinkKey);
        foreach (var logEvent in sink.Events)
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

    private void CreateProductionFactory(Action<IServiceCollection> configureTestServices)
    {
        var factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment("Production");
                builder.ConfigureTestServices(configureTestServices);
            });
        _disposables.Add(factory);
        this.ScenarioContext.SetHttpClient(factory.CreateClient());
        this.ScenarioContext.SetServiceProvider(factory.Services);
    }

    private static bool ContainsSeqSink(object? instance, HashSet<object> visited)
    {
        if (instance == null || !visited.Add(instance))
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
                if (ContainsSeqSink(item, visited))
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
            if (fieldType.IsPrimitive || fieldType == typeof(string))
            {
                continue;
            }

            if (ContainsSeqSink(field.GetValue(instance), visited))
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
