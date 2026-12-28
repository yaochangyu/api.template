using FluentAssertions;
using JobBank1111.Infrastructure;
using JobBank1111.Job.DB;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Reqnroll;
using StackExchange.Redis;

namespace JobBank1111.Job.WebAPI.IntegrationTest._02_Member;

[Binding]
public class 會員Step : Steps
{
    private const string PagedIdsKey = "PagedIds";

    [BeforeScenario("member")]
    [AfterScenario("member")]
    public async Task ResetRedisAndSchema()
    {
        // 快取與結構異動不在 BaseStep 的清資料範圍，前後都要還原，避免污染其他情境
        await using var redis = await ConnectRedisAsync();
        await redis.GetDatabase().ExecuteAsync("FLUSHDB");

        await ExecuteSqlAsync("""
            IF OBJECT_ID('Member_Unavailable') IS NOT NULL EXEC sp_rename 'Member_Unavailable', 'Member';
            IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'UX_Member_Email_Test')
                DROP INDEX UX_Member_Email_Test ON Member;
            """);
    }

    [Given(@"資料庫的 Member Email 有唯一索引")]
    public Task Given資料庫的MemberEmail有唯一索引()
    {
        return ExecuteSqlAsync("CREATE UNIQUE INDEX UX_Member_Email_Test ON Member (Email);");
    }

    [Given(@"資料庫的 Member 資料表暫時無法使用")]
    public Task Given資料庫的Member資料表暫時無法使用()
    {
        return ExecuteSqlAsync("EXEC sp_rename 'Member', 'Member_Unavailable';");
    }

    [Given(@"資料庫依序新增 Member 資料")]
    public async Task Given資料庫依序新增Member資料(Table table)
    {
        await using var dbContext = await this.ScenarioContext.GetMemberDbContextFactory().CreateDbContextAsync();
        // 逐筆存檔，確保 SequenceId 依表格順序遞增
        foreach (var row in table.Rows)
        {
            dbContext.Members.Add(new DB.Member
            {
                Id = row["Id"],
                Email = row["Email"],
                Name = row["Name"],
                Age = int.Parse(row["Age"]),
                CreatedAt = this.ScenarioContext.GetUtcNow()!.Value
            });
            await dbContext.SaveChangesAsync();
        }
    }

    [Given(@"測試伺服器提供回傳指定 FailureCode 的端點")]
    public void Given測試伺服器提供回傳指定FailureCode的端點()
    {
        ReplaceHttpClient(services => services.AddControllers()
            .AddApplicationPart(typeof(FailureCodeTestController).Assembly));
    }

    [Given(@"測試伺服器的 Uuid 產生器會拋出非預期例外")]
    public void Given測試伺服器的Uuid產生器會拋出非預期例外()
    {
        ReplaceHttpClient(services => services.AddScoped<IUuidProvider, ThrowingUuidProvider>());
    }

    [When(@"調用端以每頁 (\d+) 筆逐頁取得全部會員")]
    public async Task When調用端逐頁取得全部會員(int pageSize)
    {
        var client = this.ScenarioContext.GetHttpClient();
        var ids = new List<string>();
        string? token = null;
        for (var page = 0; page < 10; page++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "api/v2/members:cursor");
            request.Headers.Add(PagingHeaders.PageSizeHeaderName, pageSize.ToString());
            if (token != null)
            {
                request.Headers.Add(PagingHeaders.NextPageTokenHeaderName, token);
            }

            var response = await client.SendAsync(request);
            var body = await response.Content.ReadAsStringAsync();
            response.IsSuccessStatusCode.Should().BeTrue(body);
            var json = System.Text.Json.Nodes.JsonNode.Parse(body)!;
            ids.AddRange(json["items"]!.AsArray().Select(p => p!["id"]!.GetValue<string>()));

            // 最後一頁目前會回傳原本的令牌，所以令牌沒有變化也視為結束
            var nextToken = json["nextPageToken"]?.GetValue<string>();
            if (string.IsNullOrEmpty(nextToken) || nextToken == token)
            {
                break;
            }

            token = nextToken;
        }

        this.ScenarioContext.Set(ids, PagedIdsKey);
    }

    [Then(@"逐頁取得的會員 Id 依序為 ""(.*)""")]
    public void Then逐頁取得的會員Id依序為(string expected)
    {
        var actual = this.ScenarioContext.Get<List<string>>(PagedIdsKey);
        string.Join(",", actual).Should().Be(expected);
    }

    [Then(@"分頁快取已寫入")]
    public async Task Then分頁快取已寫入()
    {
        // 產品端寫快取沒有 await，先確認寫入完成，下一個請求才必定讀得到
        await using var redis = await ConnectRedisAsync();
        var server = redis.GetServer(redis.GetEndPoints().Single());
        for (var retry = 0; retry < 100; retry++)
        {
            if (await server.DatabaseSizeAsync() > 0)
            {
                return;
            }

            await Task.Delay(100);
        }

        Assert.Fail("10 秒內 Redis 沒有任何快取鍵");
    }

    [Then(@"預期回傳的會員 Id 依序為 ""(.*)""")]
    public void Then預期回傳的會員Id依序為(string expected)
    {
        var items = this.ScenarioContext.GetJsonNode()["items"]?.AsArray();
        items.Should().NotBeNull($"回應應包含 items：{this.ScenarioContext.GetHttpResponseBody()}");
        string.Join(",", items!.Select(p => p!["id"]!.GetValue<string>())).Should().Be(expected);
    }

    [Then(@"預期資料庫中 Email 為 ""(.*)"" 的會員筆數為 (\d+)")]
    public async Task Then預期資料庫中Email的會員筆數為(string email, int expected)
    {
        await using var dbContext = await this.ScenarioContext.GetMemberDbContextFactory().CreateDbContextAsync();
        (await dbContext.Members.CountAsync(p => p.Email == email)).Should().Be(expected);
    }

    [Then(@"預期回傳內容的 code 不是 ""(.*)""")]
    public void Then預期回傳內容的code不是(string unexpected)
    {
        this.ScenarioContext.GetJsonNode()["code"]!.GetValue<string>().Should().NotBe(unexpected);
    }

    [Then(@"預期回應內容不包含 ""(.*)""")]
    public void Then預期回應內容不包含(string unexpected)
    {
        this.ScenarioContext.GetHttpResponseBody().Should().NotContain(unexpected);
    }

    private void ReplaceHttpClient(Action<IServiceCollection> configureServices)
    {
        var server = new TestServer(this.ScenarioContext.GetUtcNow()!.Value, this.ScenarioContext.GetUserId()!)
            .WithWebHostBuilder(builder => builder.ConfigureTestServices(configureServices));
        this.ScenarioContext.SetHttpClient(server.CreateClient());
        this.ScenarioContext.SetServiceProvider(server.Services);
    }

    private static Task<ConnectionMultiplexer> ConnectRedisAsync()
    {
        var options = ConfigurationOptions.Parse(Environment.GetEnvironmentVariable(nameof(SYS_REDIS_URL))!);
        options.AllowAdmin = true;
        return ConnectionMultiplexer.ConnectAsync(options);
    }

    private static async Task ExecuteSqlAsync(string sql)
    {
        var options = new DbContextOptionsBuilder<MemberDbContext>()
            .UseSqlServer(Environment.GetEnvironmentVariable(nameof(SYS_DATABASE_CONNECTION_STRING)))
            .Options;
        await using var dbContext = new MemberDbContext(options);
        Testing.Common.SqlServerGenerateScript.OnlySupportLocal(dbContext.Database.GetConnectionString());
        await dbContext.Database.ExecuteSqlRawAsync(sql);
    }

    private class ThrowingUuidProvider : IUuidProvider
    {
        public string NewId() => throw new NotSupportedException("非預期例外");
    }
}
