using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
#if USE_POSTGRES
using Testcontainers.PostgreSql;
#else
using Testcontainers.MsSql;
#endif
#if USE_REDIS
using Testcontainers.Redis;
#endif

namespace JobBank1111.Testing.Common;

public class TestContainerFactory
{
#if USE_REDIS
    // TODO:docker hub 有訪問次數限制，需要一台 proxy server
    public static async Task<RedisContainer> CreateRedisContainerAsync()
    {
        var redisContainer = new RedisBuilder("redis:7.4-alpine")
            .WithCleanUp(true)
            .WithAutoRemove(true)
            .Build();
        await redisContainer.StartAsync();
        return redisContainer;
    }

#endif
#if USE_POSTGRES
    public static async Task<PostgreSqlContainer> CreatePostgreSqlContainerAsync()
    {
        var waitStrategy = Wait.ForUnixContainer().UntilCommandIsCompleted("pg_isready");
        var container = new PostgreSqlBuilder("postgres:18-alpine")
            .WithPortBinding(5432, assignRandomHostPort: true)
            .WithWaitStrategy(waitStrategy)
            .WithUsername("postgres")
            .WithPassword("postgres")
            .WithCleanUp(true)
            .WithAutoRemove(true)
            .Build();
        await container.StartAsync();
        return container;
    }
#else
    public static async Task<MsSqlContainer> CreateMsSqlContainerAsync()
    {
        var container = new MsSqlBuilder("mcr.microsoft.com/mssql/server:2022-CU17-ubuntu-22.04")
            .WithPassword("pass@w0rd1~")
            .WithEnvironment("ACCEPT_EULA", "Y")
            .WithEnvironment("MSSQL_PID", "Developer")
            .WithPortBinding(1433, assignRandomHostPort: true)
            .WithCleanUp(true)
            .WithAutoRemove(true)
            .Build();
        await container.StartAsync();
        return container;
    }
#endif

    public static async Task<IContainer> CreateMockServerContainerAsync()
    {
        var container = new ContainerBuilder("mockserver/mockserver:5.15.0")
            .WithPortBinding(1080, assignRandomHostPort: true)
            .WithCleanUp(true)
            .WithAutoRemove(true)
            .Build();
        await container.StartAsync();
        return container;
    }

    public static string GetMockServerConnection(IContainer container)
    {
        var port = container.GetMappedPublicPort(1080);
        return $"http://{container.Hostname}:{port}";
    }
}