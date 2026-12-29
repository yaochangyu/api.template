using System.Data.Common;
using System.Text.Json;
using JobBank1111.Job.DB;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
#if !USE_POSTGRES
using Microsoft.Data.SqlClient;
#endif
using Microsoft.EntityFrameworkCore;
#if USE_REDIS
using Microsoft.Extensions.Caching.Distributed;
#endif
using Microsoft.Extensions.Diagnostics.HealthChecks;
#if USE_POSTGRES
using Npgsql;
#endif

namespace JobBank1111.Job.WebAPI;

public static class HealthCheckExtensions
{
    private static readonly TimeSpan CheckTimeout = TimeSpan.FromSeconds(3);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public static IServiceCollection AddAppHealthChecks(this IServiceCollection services)
    {
        var healthChecks = services.AddHealthChecks();
#if USE_POSTGRES
        healthChecks.AddCheck<DatabaseHealthCheck>("postgres", tags: ["ready"], timeout: CheckTimeout);
#else
        healthChecks.AddCheck<DatabaseHealthCheck>("sqlserver", tags: ["ready"], timeout: CheckTimeout);
#endif
#if USE_REDIS
        healthChecks.AddCheck<RedisHealthCheck>("redis", tags: ["ready"], timeout: CheckTimeout);
#endif

        return services;
    }

    public static IEndpointRouteBuilder MapAppHealthChecks(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapHealthChecks("/health/live", new HealthCheckOptions
        {
            Predicate = _ => false,
            ResponseWriter = WriteLivenessResponse
        }).AllowAnonymous();

        endpoints.MapHealthChecks("/health/ready", new HealthCheckOptions
        {
            Predicate = registration => registration.Tags.Contains("ready"),
            ResponseWriter = WriteReadinessResponse
        }).AllowAnonymous();

        return endpoints;
    }

    private static Task WriteLivenessResponse(HttpContext context, HealthReport report)
    {
        context.Response.ContentType = "application/json; charset=utf-8";
        var payload = new { status = report.Status.ToString() };
        return context.Response.WriteAsync(JsonSerializer.Serialize(payload, JsonOptions), context.RequestAborted);
    }

    private static Task WriteReadinessResponse(HttpContext context, HealthReport report)
    {
        context.Response.ContentType = "application/json; charset=utf-8";
        var checks = report.Entries.ToDictionary(
            entry => entry.Key,
            entry => new { status = entry.Value.Status.ToString() });
        var payload = new
        {
            status = report.Status.ToString(),
            checks
        };
        return context.Response.WriteAsync(JsonSerializer.Serialize(payload, JsonOptions), context.RequestAborted);
    }

    private sealed class DatabaseHealthCheck(IDbContextFactory<MemberDbContext> dbContextFactory) : IHealthCheck
    {
        public async Task<HealthCheckResult> CheckHealthAsync(
            HealthCheckContext context,
            CancellationToken cancellationToken = default)
        {
            await using var connection = await CreateConnectionAsync(cancellationToken);
            await connection.OpenAsync(cancellationToken);
            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT 1";
            await command.ExecuteScalarAsync(cancellationToken);
            return HealthCheckResult.Healthy();
        }

        // 用獨立連線並限制連線逾時：逾時由驅動程式自己收尾，不會留下沒人等待的工作或仍開著的連線
        private async Task<DbConnection> CreateConnectionAsync(CancellationToken cancellationToken)
        {
            await using var dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
            var connectionString = dbContext.Database.GetConnectionString();
            var maxSeconds = (int)CheckTimeout.TotalSeconds;
#if USE_POSTGRES
            var builder = new NpgsqlConnectionStringBuilder(connectionString);
            builder.Timeout = builder.Timeout == 0 ? maxSeconds : Math.Min(builder.Timeout, maxSeconds);
            builder.CommandTimeout = maxSeconds;
            return new NpgsqlConnection(builder.ConnectionString);
#else
            var builder = new SqlConnectionStringBuilder(connectionString);
            builder.ConnectTimeout = builder.ConnectTimeout == 0 ? maxSeconds : Math.Min(builder.ConnectTimeout, maxSeconds);
            builder.ConnectRetryCount = 0;
            builder.CommandTimeout = maxSeconds;
            return new SqlConnection(builder.ConnectionString);
#endif
        }
    }
#if USE_REDIS

    private sealed class RedisHealthCheck(IDistributedCache distributedCache) : IHealthCheck
    {
        private const string HealthCheckKey = "health:ready:ping";

        public async Task<HealthCheckResult> CheckHealthAsync(
            HealthCheckContext context,
            CancellationToken cancellationToken = default)
        {
            await distributedCache.GetAsync(HealthCheckKey, cancellationToken).WaitAsync(cancellationToken);
            return HealthCheckResult.Healthy();
        }
    }
#endif
}
