using JobBank1111.Infrastructure;
using JobBank1111.Infrastructure.TraceContext;
using JobBank1111.Job.WebAPI;
using JobBank1111.Job.WebAPI.Member;
using Microsoft.AspNetCore.Mvc;
using Serilog;
using Serilog.Events;

Log.Logger = new LoggerConfiguration()
    .MinimumLevel.Information()
    .MinimumLevel.Override("Microsoft.AspNetCore", LogEventLevel.Warning)
    .Enrich.FromLogContext()
    .WriteTo.Console()
    .WriteTo.File(
        "logs/host-.txt",
        rollingInterval: RollingInterval.Day,
        retainedFileCountLimit: 31,
        fileSizeLimitBytes: 100 * 1024 * 1024,
        rollOnFileSizeLimit: true)
    .CreateLogger();
Log.Information("Starting web host");

try
{
    if (Array.FindIndex(args, x => x == "--local") >= 0)
    {
        var envFolder = EnvironmentUtility.FindParentFolder("env");
        EnvironmentUtility.ReadEnvironmentFile(envFolder, "local.env");
    }

    var builder = WebApplication.CreateBuilder(args);

    // Add services to the container.
    builder.Services.AddSingleton(p => JsonSerializeFactory.DefaultOptions);

    builder.Services.AddControllers()
        .AddJsonOptions(options =>
        {
            JsonSerializeFactory.Apply(options.JsonSerializerOptions);
        })
        .ConfigureApiBehaviorOptions(options =>
        {
            options.InvalidModelStateResponseFactory = context =>
            {
                var traceId = context.HttpContext.RequestServices
                    .GetService<IContextGetter<TraceContext>>()?.Get()?.TraceId
                    ?? context.HttpContext.TraceIdentifier;
                return new BadRequestObjectResult(new Failure
                {
                    Code = nameof(FailureCode.ValidationError),
                    Message = "輸入格式錯誤",
                    TraceId = traceId
                });
            };
        });
    builder.Host
        .UseSerilog((context, services, config) =>
                        {
                            config
                                .MinimumLevel.Override("Microsoft.AspNetCore", LogEventLevel.Warning)
                                .MinimumLevel.Override("System.Net.Http.HttpClient", LogEventLevel.Warning)
                                .ReadFrom.Configuration(context.Configuration)
                                .ReadFrom.Services(services)
                                .Enrich.FromLogContext()
                                .WriteTo.Console();

                            var seqUrl = context.Configuration["SYS_SEQ_URL"];
                            if (!string.IsNullOrWhiteSpace(seqUrl))
                            {
                                config.WriteTo.Seq(seqUrl, restrictedToMinimumLevel: LogEventLevel.Information,
                                    period: TimeSpan.FromSeconds(30), batchPostingLimit: 50);
                            }

                            config.WriteTo.File(
                                "logs/aspnet-.txt",
                                rollingInterval: RollingInterval.Day,
                                retainedFileCountLimit: 31,
                                fileSizeLimitBytes: 100 * 1024 * 1024,
                                rollOnFileSizeLimit: true);
                        },
            // 每個主機用自己的 logger，不寫回靜態 Log.Logger，避免同一行程的多個主機互相覆蓋或關閉
            preserveStaticLogger: true
        );

    // 確定物件都有設定 DI Container
    builder.Host.UseDefaultServiceProvider(p =>
    {
        p.ValidateScopes = true;
        p.ValidateOnBuild = true;
    });
    var configuration = builder.Configuration;
    builder.Services.AddCacheProviderFactory(configuration);

    // OpenAPI support
    builder.Services.AddOpenApi();
    builder.Services.AddHttpContextAccessor();
    // API Contract implementations (v1: API First)
    builder.Services.AddScoped<JobBank1111.Job.WebAPI.Contract.IMemberV1Controller, JobBank1111.Job.WebAPI.Member.MemberV1ControllerImpl>();
    // v2: Code First - no interface registration needed

    builder.Services.AddSingleton<TimeProvider>(_ => TimeProvider.System);
    builder.Services.AddContextAccessor();
    builder.Services.AddSysEnvironments();
    builder.Services.AddScoped<IUuidProvider, UuidProvider>();
    builder.Services.AddScoped<MemberHandler>();
    builder.Services.AddScoped<MemberRepository>();
    builder.Services.AddExternalApiHttpClient();
    builder.Services.AddDatabase();
    builder.Services.AddAppHealthChecks();
    var app = builder.Build();

    // Configure the HTTP request pipeline.
    if (app.Environment.IsDevelopment())
    {
        app.MapOpenApi();
    }

    app.UseHttpsRedirection();
    app.UseRouting();
    app.UseMiddleware<TraceContextMiddleware>();
    app.UseMiddleware<MeasurementMiddleware>();
    app.UseSerilogRequestLogging(options =>
    {
        // 未指定時會寫到靜態 Log.Logger，必須指向本主機的 logger
        options.Logger = app.Services.GetRequiredService<Serilog.ILogger>();
        options.GetLevel = (_, _, ex) =>
            ex != null ? LogEventLevel.Error : LogEventLevel.Information;
        options.EnrichDiagnosticContext = (diagnosticContext, httpContext) =>
        {
            var traceId = httpContext.RequestServices
                .GetService<IContextGetter<TraceContext>>()?.Get()?.TraceId
                ?? httpContext.TraceIdentifier;
            diagnosticContext.Set("TraceId", traceId);
        };
    });
    app.UseMiddleware<ExceptionHandlingMiddleware>();
    app.UseMiddleware<UnauthorizedCheckMiddleware>();
    app.UseMiddleware<RequestParameterLoggerMiddleware>();
    app.UseAuthorization();

    app.MapControllers();
    app.MapAppHealthChecks();

    app.Run();
    return 0;
}
catch (Exception ex)
{
    Log.Fatal(ex, "Host terminated unexpectedly");
    return 1;
}
finally
{
    Log.CloseAndFlush();
}

namespace JobBank1111.Job.WebAPI
{
    public partial class Program
    {
    }
}