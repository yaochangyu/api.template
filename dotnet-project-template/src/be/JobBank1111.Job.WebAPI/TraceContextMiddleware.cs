using System.Security.Claims;
using JobBank1111.Infrastructure.TraceContext;
using Microsoft.AspNetCore.Authorization;

namespace JobBank1111.Job.WebAPI;

public class TraceContextMiddleware(RequestDelegate next, IHostEnvironment environment)
{
    public async Task Invoke(HttpContext httpContext, ILogger<TraceContextMiddleware> logger)
    {
        var traceId = httpContext.Request.Headers[SysHeaderNames.TraceId].FirstOrDefault();

        // 若調用端沒有傳入 traceId，則使用請求追蹤識別碼
        if (string.IsNullOrWhiteSpace(traceId))
        {
            traceId = httpContext.TraceIdentifier;
        }

        // 先寫入回應標頭，確保 401 等提前結束的回應也帶有 TraceId
        httpContext.Response.Headers.TryAdd(SysHeaderNames.TraceId, traceId);

        // 範本沒有內建登入驗證：假登入只在 Development 環境啟用；
        // 上線前請在此處替換為真實的驗證機制（如 JWT Bearer / Cookie Authentication）
        if (environment.IsDevelopment())
        {
            Signin(httpContext);
        }

        var allowAnonymous = httpContext.GetEndpoint()?.Metadata.GetMetadata<IAllowAnonymous>() != null;
        if (!allowAnonymous && httpContext.User.Identity?.IsAuthenticated != true)
        {
            httpContext.Response.StatusCode = StatusCodes.Status401Unauthorized;
            await httpContext.Response.WriteAsJsonAsync(new Failure
            {
                Code = nameof(FailureCode.Unauthorized),
                Message = "not login",
                TraceId = traceId
            }, httpContext.RequestAborted);
            return;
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