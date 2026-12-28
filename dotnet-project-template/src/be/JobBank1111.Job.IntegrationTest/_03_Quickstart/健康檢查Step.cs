using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Caching.StackExchangeRedis;
using Microsoft.Extensions.DependencyInjection;
using Reqnroll;

namespace JobBank1111.Job.WebAPI.IntegrationTest._03_Quickstart;

[Binding]
public class 健康檢查Step : Steps
{
    [Given(@"測試伺服器連不上資料庫")]
    public void Given測試伺服器連不上資料庫()
    {
        const string unreachableDb =
            "Server=127.0.0.1,1;Database=Member;User Id=sa;Password=dummy;TrustServerCertificate=True;Connect Timeout=1;";
        CreateIsolatedClient(nameof(SYS_DATABASE_CONNECTION_STRING), unreachableDb);
    }

    [Given(@"測試伺服器健康檢查連不上 Redis")]
    public void Given測試伺服器健康檢查連不上Redis()
    {
        const string unreachableRedis = "127.0.0.1:1,abortConnect=false,connectTimeout=500,asyncTimeout=500";
        CreateIsolatedClient(
            nameof(SYS_REDIS_URL),
            unreachableRedis,
            services => services.PostConfigure<RedisCacheOptions>(options =>
                options.Configuration = unreachableRedis));
    }

    private void CreateIsolatedClient(
        string envVarName,
        string envVarValue,
        Action<IServiceCollection>? configureServices = null)
    {
        var original = Environment.GetEnvironmentVariable(envVarName);
        try
        {
            Environment.SetEnvironmentVariable(envVarName, envVarValue);
            var server = new TestServer(this.ScenarioContext.GetUtcNow()!.Value, this.ScenarioContext.GetUserId()!)
                .WithWebHostBuilder(builder =>
                {
                    builder.UseSetting(envVarName, envVarValue);
                    if (configureServices != null)
                    {
                        builder.ConfigureTestServices(configureServices);
                    }
                });
            this.ScenarioContext.SetHttpClient(server.CreateClient());
            this.ScenarioContext.SetServiceProvider(server.Services);
        }
        finally
        {
            Environment.SetEnvironmentVariable(envVarName, original);
        }
    }
}
