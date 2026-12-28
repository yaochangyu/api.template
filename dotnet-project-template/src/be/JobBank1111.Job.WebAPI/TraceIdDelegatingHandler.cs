using JobBank1111.Infrastructure.TraceContext;

namespace JobBank1111.Job.WebAPI;

/// <summary>
/// 每次發送 externalApi 請求時從當下 TraceContext 動態帶入 x-trace-id 標頭，避免重用 HttpClient 時混用 TraceId
/// </summary>
public sealed class TraceIdDelegatingHandler(IContextGetter<TraceContext> contextGetter) : DelegatingHandler
{
    protected override Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        var traceId = contextGetter.Get()?.TraceId;
        if (!string.IsNullOrWhiteSpace(traceId))
        {
            request.Headers.Remove(SysHeaderNames.TraceId);
            request.Headers.Add(SysHeaderNames.TraceId, traceId);
        }

        return base.SendAsync(request, cancellationToken);
    }
}
