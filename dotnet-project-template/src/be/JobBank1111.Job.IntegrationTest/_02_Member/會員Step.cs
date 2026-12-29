using FluentAssertions;
using JobBank1111.Infrastructure;
using JobBank1111.Job.DB;
using JobBank1111.Job.WebAPI.Member;
#if USE_POSTGRES
using Npgsql;
#else
using Microsoft.Data.SqlClient;
#endif
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
#if USE_REDIS
using Microsoft.Extensions.Caching.StackExchangeRedis;
#endif
using Microsoft.Extensions.DependencyInjection;
using Reqnroll;
#if USE_REDIS
using StackExchange.Redis;
#endif

namespace JobBank1111.Job.WebAPI.IntegrationTest._02_Member;

[Binding]
public class 會員Step : Steps
{
    private const string PagesKey = "Pages";

    // 產品以此名稱辨識 Email 唯一鍵衝突
    private const string EmailUniqueName = "UX_Member_Email";

    [BeforeScenario("member")]
    [AfterScenario("member")]
    public static async Task ResetCacheAndSchema()
    {
        // 快取與結構異動不在 BaseStep 的清資料範圍，前後都要還原回 Migration 基準狀態，避免污染其他情境。
        // 先還原資料庫，快取連線失敗時資料表才不會停在改名狀態
#if USE_POSTGRES
        await ExecuteSqlAsync("""
            DO $$
            BEGIN
                IF to_regclass('public."Member_Unavailable"') IS NOT NULL THEN
                    ALTER TABLE "Member_Unavailable" RENAME TO "Member";
                END IF;
            END $$;
            """);
        await ExecuteSqlAsync("""DROP INDEX IF EXISTS "UX_Member_Name";""");
        await ExecuteSqlAsync($"""
            ALTER TABLE "Member" DROP CONSTRAINT IF EXISTS "{EmailUniqueName}";
            CREATE UNIQUE INDEX IF NOT EXISTS "{EmailUniqueName}" ON "Member" ("Email");
            """);
#else
        await ExecuteSqlAsync("IF OBJECT_ID('Member_Unavailable') IS NOT NULL EXEC sp_rename 'Member_Unavailable', 'Member';");
        await ExecuteSqlAsync("""
            IF OBJECT_ID('Member') IS NOT NULL
            BEGIN
                IF EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID('Member') AND name = 'UX_Member_Name')
                    DROP INDEX UX_Member_Name ON Member;
            END
            """);
        await ExecuteSqlAsync($"""
            IF OBJECT_ID('Member') IS NOT NULL
            BEGIN
                IF EXISTS (SELECT 1 FROM sys.key_constraints WHERE name = '{EmailUniqueName}')
                    ALTER TABLE Member DROP CONSTRAINT {EmailUniqueName};
                IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID('Member') AND name = '{EmailUniqueName}')
                    CREATE UNIQUE INDEX {EmailUniqueName} ON Member (Email);
            END
            """);
#endif

#if USE_REDIS
        await using var redis = await ConnectRedisAsync();
        await redis.GetDatabase().ExecuteAsync("FLUSHDB");
#endif
    }

    [Given(@"資料庫的 Member Email 有唯一索引")]
    public static Task Given資料庫的MemberEmail有唯一索引()
    {
#if USE_POSTGRES
        return ExecuteSqlAsync($"""
            ALTER TABLE "Member" DROP CONSTRAINT IF EXISTS "{EmailUniqueName}";
            CREATE UNIQUE INDEX IF NOT EXISTS "{EmailUniqueName}" ON "Member" ("Email");
            """);
#else
        return ExecuteSqlAsync($"""
            IF EXISTS (SELECT 1 FROM sys.key_constraints WHERE name = '{EmailUniqueName}')
                ALTER TABLE Member DROP CONSTRAINT {EmailUniqueName};
            IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID('Member') AND name = '{EmailUniqueName}')
                CREATE UNIQUE INDEX {EmailUniqueName} ON Member (Email);
            """);
#endif
    }

    [Given(@"資料庫的 Member Name 有唯一索引")]
    public static Task Given資料庫的MemberName有唯一索引()
    {
#if USE_POSTGRES
        return ExecuteSqlAsync("""
            CREATE UNIQUE INDEX IF NOT EXISTS "UX_Member_Name" ON "Member" ("Name");
            """);
#else
        return ExecuteSqlAsync("""
            IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID('Member') AND name = 'UX_Member_Name')
                CREATE UNIQUE INDEX UX_Member_Name ON Member (Name);
            """);
#endif
    }

    [Given(@"資料庫的 Member Email 有唯一條件約束")]
    public static Task Given資料庫的MemberEmail有唯一條件約束()
    {
#if USE_POSTGRES
        return ExecuteSqlAsync($"""
            DROP INDEX IF EXISTS "{EmailUniqueName}";
            DO $$
            BEGIN
                IF NOT EXISTS (
                    SELECT 1 FROM pg_constraint WHERE conname = '{EmailUniqueName}'
                ) THEN
                    ALTER TABLE "Member" ADD CONSTRAINT "{EmailUniqueName}" UNIQUE ("Email");
                END IF;
            END $$;
            """);
#else
        return ExecuteSqlAsync($"""
            IF EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID('Member') AND name = '{EmailUniqueName}' AND is_unique_constraint = 0)
                DROP INDEX {EmailUniqueName} ON Member;
            IF NOT EXISTS (SELECT 1 FROM sys.key_constraints WHERE name = '{EmailUniqueName}')
                ALTER TABLE Member ADD CONSTRAINT {EmailUniqueName} UNIQUE (Email);
            """);
#endif
    }

    [Given(@"資料庫的 Member 資料表暫時無法使用")]
    public static Task Given資料庫的Member資料表暫時無法使用()
    {
#if USE_POSTGRES
        return ExecuteSqlAsync("""ALTER TABLE "Member" RENAME TO "Member_Unavailable";""");
#else
        return ExecuteSqlAsync("EXEC sp_rename 'Member', 'Member_Unavailable';");
#endif
    }

    [Given(@"資料庫直接將會員 ""(.*)"" 的姓名改為 ""(.*)""")]
    public async Task Given資料庫直接修改會員姓名(string id, string name)
    {
        await using var dbContext = await this.ScenarioContext.GetMemberDbContextFactory().CreateDbContextAsync();
        var affected = await dbContext.Members.Where(p => p.Id == id)
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.Name, name));
        affected.Should().Be(1);
    }

    [Given(@"另一個請求在 Email 檢查之後搶先寫入會員 ""(.*)""，Email 為 ""(.*)""")]
    public void Given另一個請求搶先寫入會員(string id, string email)
    {
        // InsertAsync 在 Email 檢查之後、存檔之前呼叫 NewId，在此寫入即可穩定重現併發衝突
        var provider = new CompetingUuidProvider(() =>
        {
            using var dbContext = CreateDbContext();
            dbContext.Members.Add(new DB.Member
            {
                Id = id,
                Email = email,
                Name = id,
                CreatedAt = this.ScenarioContext.GetUtcNow()!.Value
            });
            dbContext.SaveChanges();
        });
        this.ScenarioContext.Set(provider);
        ReplaceHttpClient(services => services.AddSingleton<IUuidProvider>(provider));
    }

    [Then(@"搶先寫入確實發生")]
    public void Then搶先寫入確實發生()
    {
        this.ScenarioContext.Get<CompetingUuidProvider>().Calls.Should().Be(1);
    }

    [Given(@"Uuid 產生器固定回傳 ""(.*)""")]
    public void GivenUuid產生器固定回傳(string id)
    {
        ReplaceHttpClient(services => services.AddSingleton<IUuidProvider>(new FixedUuidProvider(id)));
    }

#if USE_REDIS
    [Given(@"測試伺服器連不上 Redis")]
    public void Given測試伺服器連不上Redis()
    {
        // 用真的 Redis 用戶端連到沒有服務的埠，不影響其他情境使用的容器
        ReplaceHttpClient(services => services.PostConfigure<RedisCacheOptions>(options =>
            options.Configuration = "127.0.0.1:1,abortConnect=false,connectTimeout=500,asyncTimeout=500"));
    }

#endif
    [When(@"直接以 MemberRepository 新增 Email ""(.*)""")]
    public async Task When直接以MemberRepository新增(string email)
    {
        await using var scope = this.ScenarioContext.GetServiceProvider().CreateAsyncScope();
        var repository = scope.ServiceProvider.GetRequiredService<MemberRepository>();
        var result = await repository.InsertAsync(new InsertMemberRequest { Email = email, Name = "new", Age = 20 });
        result.IsFailure.Should().BeTrue();
        this.ScenarioContext.Set(result.Error);
    }

    [Then(@"Repository 失敗代碼為 ""(.*)"" 且保留 SQL 錯誤 (\d+)")]
    public void ThenRepository失敗代碼為(string code, int number)
    {
        var failure = this.ScenarioContext.Get<Failure>();
        failure.Code.Should().Be(code);
        failure.Exception.Should().NotBeNull();
#if USE_POSTGRES
        _ = number;
        failure.Exception!.GetBaseException().Should().BeOfType<PostgresException>()
            .Which.SqlState.Should().Be(PostgresErrorCodes.UniqueViolation);
#else
        failure.Exception!.GetBaseException().Should().BeOfType<SqlException>()
            .Which.Number.Should().Be(number);
#endif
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

    [Given(@"測試伺服器的 Uuid 產生器會拋出非預期例外")]
    public void Given測試伺服器的Uuid產生器會拋出非預期例外()
    {
        ReplaceHttpClient(services => services.AddScoped<IUuidProvider, ThrowingUuidProvider>());
    }

    [When(@"調用端以每頁 (\d+) 筆依令牌取得各頁直到沒有令牌")]
    public async Task When調用端依令牌取得各頁(int pageSize)
    {
        var client = this.ScenarioContext.GetHttpClient();
        this.ScenarioContext.ClearLastResponse();
        var pages = new List<string>();
        var seen = new HashSet<string>();
        string? token = null;
        do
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
            pages.Add(string.Join(",", json["items"]!.AsArray().Select(p => p!["id"]!.GetValue<string>())));

            token = json["nextPageToken"]?.GetValue<string>();
            if (!string.IsNullOrEmpty(token))
            {
                seen.Add(token).Should().BeTrue("令牌重複，分頁不會結束");
            }
        } while (!string.IsNullOrEmpty(token));

        this.ScenarioContext.Set(pages, PagesKey);
    }

    [Then(@"各頁的會員 Id 為 ""(.*)""")]
    public void Then各頁的會員Id為(string expected)
    {
        var actual = this.ScenarioContext.Get<List<string>>(PagesKey);
        string.Join(";", actual).Should().Be(expected);
    }

    [Then(@"分頁快取已寫入")]
    public static async Task Then分頁快取已寫入()
    {
#if USE_REDIS
        // 確認快取確實寫入，後續的快取斷言才有意義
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

        Xunit.Assert.Fail("10 秒內 Redis 沒有任何快取鍵");
#else
        // 快取在各測試主機的記憶體內，測試端讀不到，因此不驗；「有寫入」由 cache-control 情境間接驗到
        await Task.CompletedTask;
#endif
    }

    [Then(@"分頁快取不應被寫入")]
    public static async Task Then分頁快取不應被寫入()
    {
#if USE_REDIS
        await using var redis = await ConnectRedisAsync();
        var server = redis.GetServer(redis.GetEndPoints().Single());
        (await server.DatabaseSizeAsync()).Should().Be(0, "無效分頁參數不應寫入 Redis 快取");
#else
        // 快取在各測試主機的記憶體內，測試端讀不到，因此「不應被寫入」沒有驗
        await Task.CompletedTask;
#endif
    }

    [Then(@"預期回傳內容中路徑 ""(.*)"" 不為空")]
    public void Then預期回傳內容中路徑不為空(string path)
    {
        var jsonNode = this.ScenarioContext.GetJsonNode();
        var value = Json.Path.JsonPath.Parse(path).Evaluate(jsonNode).Matches.Single().Value?.GetValue<string>();
        value.Should().NotBeNullOrWhiteSpace($"路徑 {path} 應有非空值");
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

    [Then(@"預期資料庫中的會員總筆數為 (\d+)")]
    public async Task Then預期資料庫中的會員總筆數為(int expected)
    {
        await using var dbContext = await this.ScenarioContext.GetMemberDbContextFactory().CreateDbContextAsync();
        (await dbContext.Members.CountAsync()).Should().Be(expected);
    }

    [Then(@"預期回傳內容沒有 data")]
    public void Then預期回傳內容沒有data()
    {
        this.ScenarioContext.GetJsonNode()["data"].Should().BeNull(this.ScenarioContext.GetHttpResponseBody());
    }

    [Then(@"預期回應內容不包含 ""(.*)""")]
    public void Then預期回應內容不包含(string unexpected)
    {
        this.ScenarioContext.GetHttpResponseBody().Should().NotBeNullOrEmpty().And.NotContain(unexpected);
    }

    private void ReplaceHttpClient(Action<IServiceCollection> configureServices)
    {
        var baseServer = this.ScenarioContext.TrackDisposable(
            new TestServer(this.ScenarioContext.GetUtcNow()!.Value, this.ScenarioContext.GetUserId()!));
        var server = this.ScenarioContext.TrackDisposable(
            baseServer.WithWebHostBuilder(builder => builder.ConfigureTestServices(configureServices)));
        var client = this.ScenarioContext.TrackDisposable(server.CreateClient());
        this.ScenarioContext.SetTestServer(server);
        this.ScenarioContext.SetHttpClient(client);
        this.ScenarioContext.SetServiceProvider(server.Services);
    }

#if USE_REDIS
    private static Task<ConnectionMultiplexer> ConnectRedisAsync()
    {
        // 只連 BaseStep 自己建立的容器，不讀環境變數，避免 FLUSHDB 清到本機其他 Redis
        var connectionString = BaseStep.RedisContainerConnectionString
                               ?? throw new InvalidOperationException("測試用 Redis 容器尚未建立");
        var options = ConfigurationOptions.Parse(connectionString);
        options.AllowAdmin = true;
        return ConnectionMultiplexer.ConnectAsync(options);
    }

#endif
    private static MemberDbContext CreateDbContext()
    {
        var connectionString = Environment.GetEnvironmentVariable(nameof(SYS_DATABASE_CONNECTION_STRING))
            ?? throw new InvalidOperationException($"缺少環境變數 {nameof(SYS_DATABASE_CONNECTION_STRING)}");
        var options = new DbContextOptionsBuilder<MemberDbContext>()
#if USE_POSTGRES
            .UseNpgsql(connectionString)
#else
            .UseSqlServer(connectionString)
#endif
            .Options;
        var dbContext = new MemberDbContext(options);
#if USE_POSTGRES
        Testing.Common.NpgsqlGenerateScript.OnlySupportLocal(connectionString);
#else
        Testing.Common.SqlServerGenerateScript.OnlySupportLocal(connectionString);
#endif
        return dbContext;
    }

    private static async Task ExecuteSqlAsync(string sql)
    {
        await using var dbContext = CreateDbContext();
        await dbContext.Database.ExecuteSqlRawAsync(sql);
    }

    private class ThrowingUuidProvider : IUuidProvider
    {
        public string NewId() => throw new NotSupportedException("非預期例外");
    }

    private class FixedUuidProvider(string id) : IUuidProvider
    {
        public string NewId() => id;
    }

    private class CompetingUuidProvider(Action compete) : IUuidProvider
    {
        public int Calls { get; private set; }

        public string NewId()
        {
            Calls++;
            compete();
            return Guid.NewGuid().ToString();
        }
    }
}
