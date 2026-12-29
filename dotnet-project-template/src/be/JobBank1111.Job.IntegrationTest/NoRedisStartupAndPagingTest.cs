#if !USE_REDIS
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using DotNet.Testcontainers.Containers;
using FluentAssertions;
using JobBank1111.Job.DB;
using JobBank1111.Testing.Common;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace JobBank1111.Job.WebAPI.IntegrationTest;

/// <summary>
/// 驗證無 Redis 組合下，不設定 Redis 連線仍可啟動、通過健康檢查，且新增與分頁查詢正常。
/// </summary>
public class NoRedisStartupAndPagingTest : IAsyncLifetime
{
    private readonly List<IContainer> _ownedContainers = [];
    private string? _originalDbConn;
    private string? _originalExternalApi;
    private bool _setDbConn;
    private bool _setExternalApi;

    public async Task InitializeAsync()
    {
        TestAssistant.SetEnvironmentVariables();

        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(nameof(SYS_DATABASE_CONNECTION_STRING))))
        {
            _originalDbConn = Environment.GetEnvironmentVariable(nameof(SYS_DATABASE_CONNECTION_STRING));
#if USE_POSTGRES
            var dbContainer = await TestContainerFactory.CreatePostgreSqlContainerAsync();
            _ownedContainers.Add(dbContainer);
            var connStr = dbContainer.GetConnectionString();
#else
            var dbContainer = await TestContainerFactory.CreateMsSqlContainerAsync();
            _ownedContainers.Add(dbContainer);
            var connStr = dbContainer.GetConnectionString();
#endif
            TestAssistant.SetDbConnectionEnvironmentVariable(connStr);
            _setDbConn = true;

            await using var dbContext = new MemberDbContextFactory().CreateDbContext([]);
            await dbContext.Database.MigrateAsync();
        }

        if (string.Equals(Environment.GetEnvironmentVariable(nameof(EXTERNAL_API)), "http://localhost:5000/api", StringComparison.Ordinal))
        {
            _originalExternalApi = Environment.GetEnvironmentVariable(nameof(EXTERNAL_API));
            var mockServerContainer = await TestContainerFactory.CreateMockServerContainerAsync();
            _ownedContainers.Add(mockServerContainer);
            TestAssistant.SetExternalConnectionEnvironmentVariable(
                TestContainerFactory.GetMockServerConnection(mockServerContainer));
            _setExternalApi = true;
        }
    }

    public async Task DisposeAsync()
    {
        if (_setDbConn)
        {
            Environment.SetEnvironmentVariable(nameof(SYS_DATABASE_CONNECTION_STRING), _originalDbConn);
        }

        if (_setExternalApi)
        {
            Environment.SetEnvironmentVariable(nameof(EXTERNAL_API), _originalExternalApi);
        }

        for (var i = _ownedContainers.Count - 1; i >= 0; i--)
        {
            await _ownedContainers[i].DisposeAsync();
        }
    }

    [Fact]
    public async Task 無Redis設定時_啟動與健康檢查及分頁查詢皆正常()
    {
        await using var factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment("Testing");
                builder.ConfigureServices(services =>
                {
                    services.AddFakeContextAccessor("no-redis-test");
                    services.AddSingleton<IStartupFilter>(new TestAuthStartupFilter("no-redis-test"));
                });
            });

        using var client = factory.CreateClient();

        var readyResp = await client.GetAsync("/health/ready");
        readyResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var readyJson = JsonNode.Parse(await readyResp.Content.ReadAsStringAsync())!;
        readyJson["checks"]?["redis"].Should().BeNull("無 Redis 組合不應註冊 Redis 健康檢查");

        var email = $"no-redis-{Guid.NewGuid():N}@example.com";
        using var postContent = new StringContent(
            $$"""{"email":"{{email}}","name":"NoRedisUser","age":25}""",
            Encoding.UTF8,
            "application/json");
        var postResp = await client.PostAsync("/api/v2/members", postContent);
        postResp.StatusCode.Should().Be(HttpStatusCode.NoContent);

        using var getReq = new HttpRequestMessage(HttpMethod.Get, "/api/v2/members:offset");
        getReq.Headers.Add(PagingHeaders.PageSizeHeaderName, "20");
        getReq.Headers.Add(PagingHeaders.PageIndexHeaderName, "0");
        var getResp = await client.SendAsync(getReq);
        getResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var body = await getResp.Content.ReadAsStringAsync();
        body.Should().Contain(email);
    }
}
#endif
