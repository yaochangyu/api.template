#if !USE_REDIS
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace JobBank1111.Job.WebAPI.IntegrationTest;

/// <summary>
/// 驗證無 Redis 組合下，不設定 SYS_REDIS_URL 仍可啟動、通過健康檢查，且新增與分頁查詢正常。
/// </summary>
public class NoRedisStartupAndPagingTest
{
    [Fact]
    public async Task 無Redis設定時_啟動與健康檢查及分頁查詢皆正常()
    {
        var originalRedisUrl = Environment.GetEnvironmentVariable(nameof(SYS_REDIS_URL));
        try
        {
            Environment.SetEnvironmentVariable(nameof(SYS_REDIS_URL), null);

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
        finally
        {
            Environment.SetEnvironmentVariable(nameof(SYS_REDIS_URL), originalRedisUrl);
        }
    }
}
#endif
