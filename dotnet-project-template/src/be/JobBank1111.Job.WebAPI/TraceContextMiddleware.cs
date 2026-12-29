using System.Security.Claims;
using System.Text.RegularExpressions;
using JobBank1111.Infrastructure.TraceContext;

namespace JobBank1111.Job.WebAPI;

public partial class TraceContextMiddleware(RequestDelegate next, IHostEnvironment environment)
{
    private const int MaxTraceIdLength = 128;

    [GeneratedRegex("^[A-Za-z0-9._:-]{1,128}$")]
    private static partial Regex ValidTraceIdRegex();

    public async Task Invoke(HttpContext httpContext, ILogger<TraceContextMiddleware> logger)
    {
        var rawTraceId = httpContext.Request.Headers[SysHeaderNames.TraceId].FirstOrDefault();

        // 若調用端未傳入或格式不合法（限 1~128 個 [A-Za-z0-9._:-]），則改用請求追蹤識別碼
        var traceId = !string.IsNullOrEmpty(rawTraceId)
                      && rawTraceId.Length <= MaxTraceIdLength
                      && ValidTraceIdRegex().IsMatch(rawTraceId)
            ? rawTraceId
            : httpContext.TraceIdentifier;

        // 先寫入回應標頭，確保 401 等提前結束的回應也帶有 TraceId
        httpContext.Response.Headers.TryAdd(SysHeaderNames.TraceId, traceId);

        // 本專案沒有內建登入驗證：假登入只在 Development 環境啟用；
        // 上線前請在此處替換為真實的驗證機制（如 JWT Bearer / Cookie Authentication）
        if (environment.IsDevelopment())
        {
            Signin(httpContext);
        }

        var userId = httpContext.User.Identity?.IsAuthenticated == true
            ? httpContext.User.Identity.Name ?? "anonymous"
            : "anonymous";

        // 寫入 trace context 到 object context setter
        var contextSetter = httpContext.RequestServices.GetRequiredService<IContextSetter<TraceContext>>();
        contextSetter.Set(new TraceContext
        {
            TraceId = traceId,
            UserId = userId
        });

        // 附加 traceId 與 userId 到 log 中
        using var _ = logger.BeginScope("{Location},{TraceId},{UserId}",
                                        "TW", traceId, userId);

        await next.Invoke(httpContext);
    }

    /// <summary>
    /// 假的登入
    /// </summary>
    /// <param name="context"></param>
    private static void Signin(HttpContext context)
    {
        var claims = new[]
        {
            new Claim(ClaimTypes.NameIdentifier, "yao"),
            new Claim(ClaimTypes.Name, "yao"),
        };
        var identity = new ClaimsIdentity(claims, "Bearer");
        var principal = new ClaimsPrincipal(identity);
        context.User = principal;
    }
}
