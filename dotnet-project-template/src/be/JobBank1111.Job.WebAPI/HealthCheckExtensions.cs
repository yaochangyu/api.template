using System.Data.Common;
using System.Text.Json;
using JobBank1111.Job.DB;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.StackExchangeRedis;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;
using StackExchange.Redis;

namespace JobBank1111.Job.WebAPI;

public static class HealthCheckExtensions
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public static IServiceCollection AddAppHealthChecks(this IServiceCollection services)
    {
        services.AddHealthChecks()
            .AddCheck<SqlServerHealthCheck>("sqlserver", tags: ["ready"])
            .AddCheck<RedisHealthCheck>("redis", tags: ["ready"]);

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

    private sealed class SqlServerHealthCheck(IDbContextFactory<MemberDbContext> dbContextFactory) : IHealthCheck
    {
        public async Task<HealthCheckResult> CheckHealthAsync(
            HealthCheckContext context,
            CancellationToken cancellationToken = default)
        {
            try
            {
                await using var dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
                await dbContext.Database.ExecuteSqlRawAsync("SELECT 1", cancellationToken);
                return HealthCheckResult.Healthy();
            }
            catch (DbException)
            {
                return HealthCheckResult.Unhealthy();
            }
            catch (TimeoutException)
            {
                return HealthCheckResult.Unhealthy();
            }
            catch (InvalidOperationException)
            {
                return HealthCheckResult.Unhealthy();
            }
        }
    }

    private sealed class RedisHealthCheck(
        IOptionsMonitor<RedisCacheOptions> redisCacheOptions,
        SYS_REDIS_URL redisUrl) : IHealthCheck
    {
        public async Task<HealthCheckResult> CheckHealthAsync(
            HealthCheckContext context,
            CancellationToken cancellationToken = default)
        {
            var configuration = redisCacheOptions.CurrentValue.Configuration;
            if (string.IsNullOrWhiteSpace(configuration))
            {
                configuration = redisUrl.Value;
            }

            try
            {
                var options = ConfigurationOptions.Parse(configuration);
                if (options.ConnectTimeout > 3000)
                {
                    options.ConnectTimeout = 3000;
                }

                await using var mux = await ConnectionMultiplexer.ConnectAsync(options);
                await mux.GetDatabase().PingAsync();
                return HealthCheckResult.Healthy();
            }
            catch (RedisException)
            {
                return HealthCheckResult.Unhealthy();
            }
            catch (TimeoutException)
            {
                return HealthCheckResult.Unhealthy();
            }
            catch (ArgumentException)
            {
                return HealthCheckResult.Unhealthy();
            }
        }
    }
}
