using JobBank1111.Infrastructure.TraceContext;

namespace JobBank1111.Job.WebAPI;

public class RequestParameterLoggerMiddleware(
    RequestDelegate next,
    ILogger<RequestParameterLoggerMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext httpContext)
    {
        await next(httpContext);

        if ((httpContext.Response.StatusCode >= 200 && httpContext.Response.StatusCode < 300)
            || (httpContext.Response.StatusCode >= 400 && httpContext.Response.StatusCode < 500))
        {
            LogRequestParameters(httpContext);
        }
    }

    private void LogRequestParameters(HttpContext context)
    {
        try
        {
            var traceContext = GetTraceContext(context);
            var requestInfo = RequestInfoExtractor.ExtractRequestInfo(context);

            logger.LogInformation(
                "Request completed successfully - {Method} {Path} | TraceId: {TraceId} | UserId: {UserId} | RequestInfo: {@RequestInfo}",
                context.Request.Method,
                context.Request.Path,
                traceContext.TraceId,
                traceContext.UserId,
                requestInfo);
        }
        catch (Exception ex)
        {
            // 記錄請求參數時發生錯誤，但不影響主要流程
            logger.LogWarning(ex, "Failed to log request parameters");
        }
    }

    private static TraceContext GetTraceContext(HttpContext context)
    {
        var contextGetter = context.RequestServices.GetService<IContextGetter<TraceContext>>();
        return contextGetter?.Get() ?? new TraceContext
        {
            TraceId = context.TraceIdentifier,
            UserId = "anonymous"
        };
    }
}
