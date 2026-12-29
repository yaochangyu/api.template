using JobBank1111.Infrastructure.Caching;
using JobBank1111.Infrastructure.TraceContext;
using JobBank1111.Job.DB;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Memory;

namespace JobBank1111.Job.WebAPI;

public static class ServiceCollectionExtension
{
    public static IServiceCollection AddEnvironments(this IServiceCollection services)
    {
        services.AddSingleton<SYS_DATABASE_CONNECTION_STRING>();
        return services;
    }

    public static IServiceCollection AddContextAccessor(this IServiceCollection services)
    {
        services.AddSingleton<ContextAccessor<TraceContext>>();
        services.AddSingleton<IContextGetter<TraceContext>>(p => p.GetRequiredService<ContextAccessor<TraceContext>>());
        services.AddSingleton<IContextSetter<TraceContext>>(p => p.GetRequiredService<ContextAccessor<TraceContext>>());
        return services;
    }

    public static void AddDatabase(this IServiceCollection services)
    {
        services.AddDbContextFactory<MemberDbContext>((provider,
                                                       builder) =>
        {
            var environment = provider.GetRequiredService<SYS_DATABASE_CONNECTION_STRING>();
            var connectionString = environment.Value;
            var isDevelopment = provider.GetService<IHostEnvironment>()?.IsDevelopment() == true;

#if USE_POSTGRES
            builder.UseNpgsql(connectionString)
#else
            builder.UseSqlServer(connectionString)
#endif
                .UseLoggerFactory(provider.GetService<ILoggerFactory>())
                // 抑制 EF Core 自記 SaveChangesFailed / QueryIterationFailed / CommandError，避免重複記 Error 或外洩唯一鍵衝突值；
                // 未預期 DB 例外仍由 ExceptionHandlingMiddleware 統一記錄一次 Error
                .ConfigureWarnings(w => w.Ignore(
                    CoreEventId.SaveChangesFailed,
                    CoreEventId.QueryIterationFailed,
                    RelationalEventId.CommandError));

            if (isDevelopment)
            {
                builder.EnableSensitiveDataLogging();
            }
        });
    }

    public static IHttpClientBuilder AddExternalApiHttpClient(this IServiceCollection services)
    {
        services.AddTransient<TraceIdDelegatingHandler>();

        return services.AddHttpClient("externalApi",
                                      (provider,
                                       client) =>
                                      {
                                          var externalApi = provider.GetRequiredService<EXTERNAL_API>();
                                          client.BaseAddress = new Uri(externalApi.Value);
                                      })
            .AddHttpMessageHandler<TraceIdDelegatingHandler>()
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
            {
                // 改成 true，會快取 Cookie
                UseCookies = false
            });
    }

    public static IServiceCollection AddSysEnvironments(this IServiceCollection services)
    {
        services.AddSingleton<SYS_DATABASE_CONNECTION_STRING>();
#if USE_REDIS
        services.AddSingleton<SYS_REDIS_URL>();
#endif
        services.AddSingleton<EXTERNAL_API>();
        return services;
    }

    public static IServiceCollection AddCacheProviderFactory(this IServiceCollection services,
                                                             IConfiguration configuration)
    {
        services.AddSingleton(p =>
        {
            var expiration = configuration.GetValue<TimeSpan>(nameof(DEFAULT_CACHE_EXPIRATION));
            var expirationToNow = DateTimeOffset.Now.Add(expiration);
            var absoluteExpiration = expirationToNow - DateTimeOffset.Now;
            var options = new CacheProviderOptions { AbsoluteExpiration = expiration };
            return options;
        });

        services.AddMemoryCache();
#if USE_REDIS
        services.AddStackExchangeRedisCache((options) =>
        {
            var connectionString = configuration.GetValue<string>(nameof(SYS_REDIS_URL));

            // options.ConfigurationOptions = new StackExchange.Redis.ConfigurationOptions
            // {
            //     EndPoints = { connectionString },
            //     DefaultDatabase = 0,
            // };

            options.Configuration = connectionString;

            // options.InstanceName = "SampleInstance";
        });
#else
        services.AddDistributedMemoryCache();
#endif

        services.AddSingleton<ICacheProviderFactory>(p =>
        {
            var memoryCache = p.GetRequiredService<IMemoryCache>();
            var distributedCache = p.GetRequiredService<IDistributedCache>();
            var cacheProviderOptions = p.GetRequiredService<CacheProviderOptions>();
            var factory = new CacheProviderFactory(memoryCache, distributedCache, cacheProviderOptions);
            return factory;
        });

        return services;
    }
}