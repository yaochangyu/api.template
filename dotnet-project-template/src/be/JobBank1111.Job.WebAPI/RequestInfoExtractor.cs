namespace JobBank1111.Job.WebAPI;

public static class RequestInfoExtractor
{
    // 只記錄白名單標頭，避免洩漏 Authorization、Cookie、x-api-key 等機密或個資（L2）
    private static readonly HashSet<string> AllowedHeaders = new(StringComparer.OrdinalIgnoreCase)
    {
        "Host",
        "Accept",
        "Content-Type",
        "User-Agent",
        SysHeaderNames.TraceId,
        PagingHeaders.PageIndexHeaderName,
        PagingHeaders.PageSizeHeaderName,
        PagingHeaders.CacheControlHeaderName
    };

    /// <summary>
    /// 擷取可安全記錄的請求資訊（預設不記 Request Body 與 Query，Header 採白名單）
    /// </summary>
    public static object ExtractRequestInfo(HttpContext context)
    {
        var parameters = new Dictionary<string, object>();

        if (context.Request.RouteValues.Count > 0)
        {
            parameters["Route"] = context.Request.RouteValues.ToDictionary(kv => kv.Key, kv => kv.Value);
        }

        var headers = context.Request.Headers
            .Where(h => AllowedHeaders.Contains(h.Key))
            .ToDictionary(kv => kv.Key, kv => kv.Value.ToString());

        if (headers.Count > 0)
        {
            parameters["Headers"] = headers;
        }

        parameters["Method"] = context.Request.Method;
        parameters["Path"] = context.Request.Path.ToString();
        parameters["ContentType"] = context.Request.ContentType ?? "";
        parameters["ContentLength"] = context.Request.ContentLength ?? 0;

        return parameters;
    }
}
