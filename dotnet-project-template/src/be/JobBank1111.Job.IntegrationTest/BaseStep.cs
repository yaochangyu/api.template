using System.Net;
using System.Net.Mime;
using Microsoft.AspNetCore.Http;
using System.Text;
using System.Text.Json.JsonDiffPatch;
using System.Text.Json.JsonDiffPatch.Xunit;
using System.Text.Json.Nodes;
using DotNet.Testcontainers.Containers;
using FluentAssertions;
using Flurl;
using JobBank1111.Job.DB;
using JobBank1111.Testing.Common;
using JobBank1111.Testing.Common.MockServer;
using Json.Path;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Reqnroll;
using Xunit;
using Xunit.Abstractions;

[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace JobBank1111.Job.WebAPI.IntegrationTest;

[Binding]
[CollectionDefinition("JobBank1111.Job.IntegrationTest", DisableParallelization = true)]
public class BaseStep : Steps
{
    private readonly ITestOutputHelper _testOutputHelper;
    private static HttpClient? ExternalClient;
    static IServiceProvider? ServiceProvider;
    private static readonly List<IContainer> TestContainers = [];

#if USE_REDIS
    /// <summary>
    /// 本次測試自行建立的 Redis 容器連線字串；需要清除資料時只能用這個值
    /// </summary>
    public static string? RedisContainerConnectionString { get; private set; }

#endif
    private const string StringEquals = "字串等於";
    private const string NumberEquals = "數值等於";
    private const string BoolEquals = "布林值等於";
    private const string JsonEquals = "Json等於";
    private const string DateTimeEquals = "時間等於";

    private const string OperationTypes = StringEquals
                                          + "|" + NumberEquals
                                          + "|" + BoolEquals
                                          + "|" + JsonEquals
                                          + "|" + DateTimeEquals;

    public BaseStep(ITestOutputHelper testOutputHelper)
    {
        this._testOutputHelper = testOutputHelper;
    }

    [BeforeTestRun]
    public static async Task BeforeTestRun()
    {
        //建立容器
        await CreateContainersAsync();
        TestAssistant.SetEnvironmentVariables();

        //建立當前測試步驟所需要的 DI Containers
        ServiceProvider = CreateServiceProvider();

        await InitialDatabase(ServiceProvider);

        async Task InitialDatabase(IServiceProvider serviceProvider)
        {
            var dbContextFactory = serviceProvider.GetRequiredService<IDbContextFactory<MemberDbContext>>();
            await using var dbContext = await dbContextFactory.CreateDbContextAsync();
            await dbContext.Initial();
        }

        async Task CreateContainersAsync()
        {
#if USE_POSTGRES
            var dbContainer = await TestContainerFactory.CreatePostgreSqlContainerAsync();
#else
            var dbContainer = await TestContainerFactory.CreateMsSqlContainerAsync();
#endif
            TestContainers.Add(dbContainer);
            var dbConnectionString = dbContainer.GetConnectionString();
            TestAssistant.SetDbConnectionEnvironmentVariable(dbConnectionString);
#if USE_REDIS
            var redisContainer = await TestContainerFactory.CreateRedisContainerAsync();
            TestContainers.Add(redisContainer);
            var redisDomainUrl = redisContainer.GetConnectionString();
            TestAssistant.SetRedisConnectionEnvironmentVariable(redisDomainUrl);
            RedisContainerConnectionString = redisDomainUrl;
#endif

            var mockServerContainer = await TestContainerFactory.CreateMockServerContainerAsync();
            TestContainers.Add(mockServerContainer);
            var externalUrl = TestContainerFactory.GetMockServerConnection(mockServerContainer);
            TestAssistant.SetExternalConnectionEnvironmentVariable(externalUrl);
            ExternalClient = new HttpClient() { BaseAddress = new Uri(externalUrl) };
        }
    }

    [AfterTestRun]
    public static async Task AfterTestRun()
    {
        ExternalClient?.Dispose();
        ExternalClient = null;

        if (ServiceProvider is IAsyncDisposable asyncDisposable)
        {
            await asyncDisposable.DisposeAsync();
        }
        else if (ServiceProvider is IDisposable disposable)
        {
            disposable.Dispose();
        }

        List<Exception>? errors = null;
        for (var i = TestContainers.Count - 1; i >= 0; i--)
        {
            try
            {
                await TestContainers[i].DisposeAsync();
            }
            catch (Exception ex)
            {
                errors ??= new List<Exception>();
                errors.Add(ex);
            }
        }

        TestContainers.Clear();
        if (errors is { Count: > 0 })
        {
            throw new AggregateException(errors);
        }
    }

    [BeforeScenario]
    public static Task BeforeScenario()
    {
        ClearData(ServiceProvider);
        return Task.CompletedTask;
    }

    [AfterScenario(Order = int.MaxValue)]
    public void DisposeScenarioResources()
    {
        this.ScenarioContext.DisposeTrackedResources();
    }

    private static IServiceProvider CreateServiceProvider()
    {
        var services = new ServiceCollection();
        services.AddSysEnvironments();
        services.AddLogging(builder => builder.AddConsole());
        services.AddDatabase();

        var serviceProvider = services.BuildServiceProvider();
        return serviceProvider;
    }

    private static void ClearData(IServiceProvider? serviceProvider)
    {
        if (serviceProvider is null)
        {
            throw new InvalidOperationException("ServiceProvider 尚未初始化");
        }
        var contextFactory = serviceProvider.GetRequiredService<IDbContextFactory<MemberDbContext>>();
        using var dbContext = contextFactory.CreateDbContext();
        dbContext.ClearAllData();
    }

    [Given(@"資料庫已存在 Member 資料")]
    public async Task Given資料庫已存在Member資料(Table table)
    {
        var userId = this.ScenarioContext.GetUserId();
        var now = this.ScenarioContext.GetUtcNow()
            ?? throw new InvalidOperationException("ScenarioContext 缺少 UtcNow");
        var toDb = table.CreateSet<DB.Member>(p => new DB.Member
        {
            Id = string.Empty,
            Name = null,
            Age = null,
            SequenceId = 0,
            CreatedAt = now,
            CreatedBy = userId,
            ChangedAt = now,
            ChangedBy = userId,
            Email = null
        });
        await using var dbContext = await this.ScenarioContext.GetMemberDbContextFactory().CreateDbContextAsync();
        await dbContext.Members.AddRangeAsync(toDb);
        await dbContext.SaveChangesAsync();
    }

    [Given(@"建立假端點，HttpMethod = ""(.*)""，URL = ""(.*)""，StatusCode = ""(.*)""，ResponseContent =")]
    public static async Task Given建立假端點HttpMethodUrlStatusCodeResponseContent(
        string httpMethod, string url, int statusCode, string body)
    {
        var client = ExternalClient
            ?? throw new InvalidOperationException("ExternalClient 尚未初始化");
        await MockedServerAssistant.PutNewEndPointAsync(client, httpMethod, url, statusCode, body);
    }

    [When(@"調用端發送 ""(.*)"" 請求至 ""(.*)""")]
    public async Task When調用端發送請求至(string methodName, string url)
    {
        var client = this.ScenarioContext.GetHttpClient();
        var baseUrl = client.BaseAddress?.ToString() ?? string.Empty;
        var httpMethod = new HttpMethod(methodName);
        var finalUrl = this.AppendQuery(baseUrl, url);
        var headers = this.ScenarioContext.GetOrNewHeaders();
        var body = this.ScenarioContext.GetHttpRequestBody();
        this.ScenarioContext.ClearLastResponse();

        // TestHost.ClientHandler 複製 HttpRequestMessage.Headers 時會丟棄空字串標頭，且無法送出非 ASCII 標頭；
        // 含空字串或非 ASCII 標頭的請求改以 TestServer.SendAsync 直接寫入 HttpContext.Request.Headers，以貼近真實 Kestrel 行為
        var requiresRawServerSend = headers.Values.Any(v =>
            v.Any(value => string.IsNullOrEmpty(value) || value.Any(ch => ch > 0x7F)));

        var httpResponse = requiresRawServerSend
            ? await SendViaTestServerAsync(httpMethod, finalUrl, headers, body)
            : await SendViaHttpClientAsync(client, httpMethod, finalUrl, headers, body);
        var responseBody = await httpResponse.Content.ReadAsStringAsync();
        this.ScenarioContext.SetHttpResponse(httpResponse);
        this.ScenarioContext.SetHttpResponseBody(responseBody);
        this.ScenarioContext.SetHttpStatusCode(httpResponse.StatusCode);
        if (string.IsNullOrWhiteSpace(responseBody) == false)
        {
            Console.WriteLine(responseBody);
            var jsonNode = JsonNode.Parse(responseBody)
                ?? throw new InvalidOperationException("回應 JSON 不可為 null");
            this.ScenarioContext.SetJsonNode(jsonNode);
            var jsonObject = jsonNode.AsObject();

            if (jsonObject.TryGetPropertyValue("nextPageToken", out var nextPageTokenNode))
            {
                var nextPageToken = nextPageTokenNode?.GetValue<string>();
                this.ScenarioContext.SetNextPageToken(nextPageToken);
            }
        }
    }

    private static async Task<HttpResponseMessage> SendViaHttpClientAsync(
        HttpClient client,
        HttpMethod httpMethod,
        string finalUrl,
        IHeaderDictionary headers,
        string? body)
    {
        using var httpRequest = new HttpRequestMessage(httpMethod, finalUrl);
        var contentType = MediaTypeNames.Application.Json;
        foreach (var header in headers)
        {
            if (header.Key == "content-type")
            {
                contentType = header.Value.First();
            }
            else
            {
                httpRequest.Headers.Add(header.Key, header.Value.ToArray());
            }
        }

        if (string.IsNullOrWhiteSpace(body) is false)
        {
            httpRequest.Content = new StringContent(body, Encoding.UTF8, contentType);
        }

        return await client.SendAsync(httpRequest);
    }

    private async Task<HttpResponseMessage> SendViaTestServerAsync(
        HttpMethod httpMethod,
        string finalUrl,
        IHeaderDictionary headers,
        string? body)
    {
        var factory = this.ScenarioContext.GetTestServer()
                      ?? throw new InvalidOperationException("ScenarioContext 尚未註冊 TestServerFactory，無法使用 TestServer.SendAsync");
        var uri = new Uri(finalUrl);
        var contentType = MediaTypeNames.Application.Json;

        var httpContext = await factory.Server.SendAsync(ctx =>
        {
            ctx.Request.Method = httpMethod.Method;
            ctx.Request.Path = uri.AbsolutePath;
            ctx.Request.QueryString = new Microsoft.AspNetCore.Http.QueryString(uri.Query);

            foreach (var header in headers)
            {
                if (header.Key == "content-type")
                {
                    contentType = header.Value.First();
                }
                else
                {
                    ctx.Request.Headers[header.Key] = header.Value;
                }
            }

            if (string.IsNullOrWhiteSpace(body) is false)
            {
                var bytes = Encoding.UTF8.GetBytes(body);
                ctx.Request.Body = new MemoryStream(bytes);
                ctx.Request.ContentLength = bytes.Length;
                ctx.Request.ContentType = contentType;
            }
        });

        using var reader = new StreamReader(httpContext.Response.Body, Encoding.UTF8, leaveOpen: true);
        var responseText = await reader.ReadToEndAsync();
        var responseMessage = new HttpResponseMessage((HttpStatusCode)httpContext.Response.StatusCode)
        {
            Content = new StringContent(responseText, Encoding.UTF8)
        };
        if (!string.IsNullOrEmpty(httpContext.Response.ContentType))
        {
            responseMessage.Content.Headers.TryAddWithoutValidation("Content-Type", httpContext.Response.ContentType);
        }
        foreach (var header in httpContext.Response.Headers)
        {
            responseMessage.Headers.TryAddWithoutValidation(header.Key, header.Value.ToArray());
        }

        return responseMessage;
    }

    private static void ContentShouldBe(JsonNode srcJsonNode, string selectPath, string operationType, string expected)
    {
        var destJsonNode = JsonPath.Parse(selectPath);
        // 其他型別找不到路徑時取到 null，比對自然失敗；字串與 Json 的預期值可以是空白，必須另外要求路徑存在
        if (operationType is StringEquals or JsonEquals)
        {
            destJsonNode.Evaluate(srcJsonNode).Matches.Should().NotBeEmpty($"回應應有路徑 {selectPath}");
        }

        switch (operationType)
        {
            case StringEquals:
            {
                var actual = destJsonNode.Evaluate(srcJsonNode).Matches.FirstOrDefault()?.Value?.GetValue<string>();
                var errorReason =
                    $"{nameof(operationType)}: [{operationType}], {nameof(selectPath)}: [{selectPath}], {nameof(expected)}: [{expected}], {nameof(actual)}: [{actual}]";
                actual.Should().Be(expected, errorReason);
                break;
            }
            case NumberEquals:
            {
                var actual = destJsonNode.Evaluate(srcJsonNode).Matches.FirstOrDefault()?.Value?.GetValue<int>();
                var errorReason =
                    $"{nameof(operationType)}: [{operationType}], {nameof(selectPath)}: [{selectPath}], {nameof(expected)}: [{expected}], {nameof(actual)}: [{actual}]";
                actual.Should().Be(int.Parse(expected), errorReason);
                break;
            }
            case BoolEquals:
            {
                var actual = destJsonNode.Evaluate(srcJsonNode).Matches.FirstOrDefault()?.Value?.GetValue<bool>();
                var errorReason =
                    $"{nameof(operationType)}: [{operationType}], {nameof(selectPath)}: [{selectPath}], {nameof(expected)}: [{expected}], {nameof(actual)}: [{actual}]";
                actual.Should().Be(bool.Parse(expected), errorReason);
                break;
            }
            case DateTimeEquals:
            {
                var expect = DateTimeOffset.Parse(expected);
                var actual = destJsonNode.Evaluate(srcJsonNode).Matches.FirstOrDefault()
                        ?.Value
                        ?.GetValue<DateTimeOffset>();
                var errorReason =
                    $"{nameof(operationType)}: [{operationType}], {nameof(selectPath)}: [{selectPath}], {nameof(expected)}: [{expect}], {nameof(actual)}: [{actual}]";
                actual.Should().Be(expect, errorReason);
                break;
            }
            case JsonEquals:
            {
                var actual = destJsonNode.Evaluate(srcJsonNode).Matches.FirstOrDefault()?.Value;
                var expect = string.IsNullOrWhiteSpace(expected) ? null : JsonNode.Parse(expected);
                var diff = actual.Diff(expect);
                var errorReason =
                    $"{nameof(operationType)}: [{operationType}], {nameof(selectPath)}: [{selectPath}], {nameof(expected)}: [{expected}], {nameof(actual)}: [{actual?.ToJsonString()}], diff: [{diff?.ToJsonString()}]";
                actual.DeepEquals(expect).Should().BeTrue(errorReason);
                break;
            }
            default:
                throw new ArgumentOutOfRangeException(nameof(operationType), operationType, "未知的操作類型");
        }
    }

    private string AppendQuery(string baseUrl, string url)
    {
        var urlBuilder = new UrlBuilder(baseUrl, url);

        foreach (var query in this.ScenarioContext.GetAllQueryString())
        {
            urlBuilder.AddParameter(query.Key, query.Value);
        }

        return urlBuilder.BuildUrl();
    }

    [Then(@"預期回傳內容中路徑 ""(.*)"" 的""(.*)"" ""(.*)""")]
    public void Then預期回傳內容中路徑的(string selectPath, string operationType, string expected)
    {
        var srcJsonNode = this.ScenarioContext.GetJsonNode();
        ContentShouldBe(srcJsonNode, selectPath, operationType, expected);
    }

    [Then(@"預期回傳內容沒有 nextPageToken")]
    public void Then預期回傳內容沒有nextPageToken()
    {
        this.ScenarioContext.GetJsonNode().AsObject().ContainsKey("nextPageToken")
            .Should().BeFalse(this.ScenarioContext.GetHttpResponseBody());
    }

    [Then(@"預期回傳內容為")]
    public void Then預期回傳內容為(string expected)
    {
        var actual = this.ScenarioContext.GetHttpResponseBody()
            ?? throw new InvalidOperationException("HttpResponseBody 尚未設定");
        var expectedJsonNode = JsonNode.Parse(actual);
        JsonAssert.Equal(expected, actual, true);
    }

    [Given(@"調用端已準備 Header 參數")]
    public void Given調用端已準備Header參數(Table table)
    {
        foreach (var row in table.Rows)
        {
            foreach (var header in table.Header)
            {
                var value = row[header];
                if (value == "{{next-page-token}}")
                {
                    value = this.ScenarioContext.GetNextPageToken();
                }

                this.ScenarioContext.AddHttpHeader(header, value);
            }
        }
    }

    [Given(@"調用端已準備 Query 參數")]
    public void Given調用端已準備Query參數(Table table)
    {
        foreach (var row in table.Rows)
        {
            foreach (var header in table.Header)
            {
                var value = row[header];
                this.ScenarioContext.AddQueryString(header, value);
            }
        }
    }

    [Given(@"初始化測試伺服器")]
    public void Given初始化測試伺服器(Table table)
    {
        var row = table.Rows.FirstOrDefault()
            ?? throw new InvalidOperationException("缺少測試伺服器設定列");

        DateTimeOffset? now = null;
        if (row.TryGetValue("Now", out var nowText))
        {
            now = TestAssistant.ToUtc(nowText);
            this.ScenarioContext.SetUtcNow(now);
        }

        if (row.TryGetValue("UserId", out var userId))
        {
            this.ScenarioContext.SetUserId(userId);
        }

        var server = this.ScenarioContext.TrackDisposable(
            new TestServer(
                now ?? throw new InvalidOperationException("缺少 Now 設定"),
                userId ?? string.Empty));
        var httpClient = this.ScenarioContext.TrackDisposable(server.CreateClient());
        this.ScenarioContext.SetTestServer(server);
        this.ScenarioContext.SetHttpClient(httpClient);
        this.ScenarioContext.SetServiceProvider(server.Services);
    }

    [Given(@"調用端已準備 Body 參數\(Json\)")]
    public void Given調用端已準備Body參數Json(string json)
    {
        this.ScenarioContext.SetHttpRequestBody(json);
    }

    [Then(@"預期資料庫已存在 Member 資料為")]
    public async Task Then預期資料庫已存在Member資料為(Table table)
    {
        await using var dbContext = await this.ScenarioContext.GetMemberDbContextFactory().CreateDbContextAsync();
        var actual = await dbContext.Members.AsNoTracking().ToListAsync();
        table.CompareToSet(actual);
    }

    [Then(@"預期得到 HttpStatusCode 為 ""(.*)""")]
    public void Then預期得到HttpStatusCode為(int expected)
    {
        var actual = (int)this.ScenarioContext.GetHttpStatusCode();
        actual.Should().Be(expected);
    }

    [Then(@"預期得到 Header 為")]
    public void Then預期得到Header為(Table table)
    {
        var response = this.ScenarioContext.GetHttpResponse()
            ?? throw new InvalidOperationException("HttpResponse 尚未設定");
        table.Rows.Should().ContainSingle("一次回應只比對一列 Header");
        var row = table.Rows.Single();
        table.Header.Should().OnlyHaveUniqueItems("同名欄位只會比到第一欄");
        foreach (var name in table.Header)
        {
            var found = response.Headers.TryGetValues(name, out var values)
                        || response.Content.Headers.TryGetValues(name, out values);
            found.Should().BeTrue($"回應標頭缺少 {name}");
            string.Join(",", values!).Should().Be(row[name], $"回應標頭 {name} 的值應相符");
        }
    }

    [Given(@"調用端已準備以下 Query 參數")]
    public void Given調用端已準備以下Query參數(Table table)
    {
        foreach (var row in table.Rows)
        {
            foreach (var header in table.Header)
            {
                var value = row[header];
                this.ScenarioContext.AddQueryString(header, value);
            }
        }
    }
}