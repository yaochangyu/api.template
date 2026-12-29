using System.Text.Json;
using JobBank1111.Job.DB;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.EntityFrameworkCore;
#if USE_REDIS
using Microsoft.Extensions.Caching.Distributed;
#endif
using Microsoft.Extensions.Diagnostics.HealthChecks;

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
        services.AddHealthChecks()
#if USE_POSTGRES
            .AddCheck<DatabaseHealthCheck>("postgres", tags: ["ready"], timeout: CheckTimeout)
#else
            .AddCheck<DatabaseHealthCheck>("sqlserver", tags: ["ready"], timeout: CheckTimeout)
#endif
#if USE_REDIS
            .AddCheck<RedisHealthCheck>("redis", tags: ["ready"], timeout: CheckTimeout)
#endif
            ;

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
            await using var dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
            await dbContext.Database.ExecuteSqlRawAsync("SELECT 1", cancellationToken).WaitAsync(cancellationToken);
            return HealthCheckResult.Healthy();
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
