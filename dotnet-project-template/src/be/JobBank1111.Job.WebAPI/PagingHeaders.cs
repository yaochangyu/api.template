using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using CSharpFunctionalExtensions;

namespace JobBank1111.Job.WebAPI;

/// <summary>
/// 分頁相關 Header 解析與驗證（v1/v2 共用）。
/// 未帶 Header 時使用預設值；帶了無效值（非數字、空字串、超出範圍、溢位或無效游標令牌）時回傳 400 ValidationError。
/// </summary>
public static class PagingHeaders
{
    public const int MaxPageSize = 100;
    public const string PageSizeHeaderName = "x-page-size";
    public const string PageIndexHeaderName = "x-page-index";
    public const string NextPageTokenHeaderName = "x-next-page-token";
    public const string CacheControlHeaderName = "cache-control";

    public static Result<(int PageIndex, int PageSize), Failure> TryGetOffsetPaging(
        this HttpRequest request,
        string? traceId,
        int defaultPageIndex = 0,
        int defaultPageSize = 10)
    {
        if (!TryParseHeaderInt(request, PageIndexHeaderName, defaultPageIndex, out var pageIndex))
        {
            return ValidationFailure<(int, int)>("頁碼格式錯誤", traceId);
        }

        if (!TryParseHeaderInt(request, PageSizeHeaderName, defaultPageSize, out var pageSize))
        {
            return ValidationFailure<(int, int)>("每頁筆數格式錯誤", traceId);
        }

        if (pageIndex < 0)
        {
            return ValidationFailure<(int, int)>("頁碼不可小於 0", traceId);
        }

        if (pageSize < 1 || pageSize > MaxPageSize)
        {
            return ValidationFailure<(int, int)>($"每頁筆數必須介於 1 到 {MaxPageSize} 之間", traceId);
        }

        if ((long)pageIndex * pageSize > int.MaxValue)
        {
            return ValidationFailure<(int, int)>("分頁偏移量超出上限", traceId);
        }

        return Result.Success<(int, int), Failure>((pageIndex, pageSize));
    }

    public static Result<(int PageSize, long LastSequenceId), Failure> TryGetCursorPaging(
        this HttpRequest request,
        string? traceId,
        int defaultPageSize = 10)
    {
        if (!TryParseHeaderInt(request, PageSizeHeaderName, defaultPageSize, out var pageSize))
        {
            return ValidationFailure<(int, long)>("每頁筆數格式錯誤", traceId);
        }

        if (pageSize < 1 || pageSize > MaxPageSize)
        {
            return ValidationFailure<(int, long)>($"每頁筆數必須介於 1 到 {MaxPageSize} 之間", traceId);
        }

        var nextPageToken = request.GetNextPageToken();
        if (!TryDecodePageToken(nextPageToken, out var lastSequenceId))
        {
            return ValidationFailure<(int, long)>("下一頁令牌格式錯誤", traceId);
        }

        return Result.Success<(int, long), Failure>((pageSize, lastSequenceId));
    }

    public static string? GetNextPageToken(this HttpRequest request)
    {
        return request.Headers.TryGetValue(NextPageTokenHeaderName, out var value)
            ? value.FirstOrDefault()
            : null;
    }

    public static bool GetNoCache(this HttpRequest request, bool defaultValue = false)
    {
        if (request.Headers.TryGetValue(CacheControlHeaderName, out var value) == false)
        {
            return defaultValue;
        }

        // 標準寫法 no-cache（可能與其他指示詞以逗號並列）
        var directives = value.ToString().Split(',', StringSplitOptions.TrimEntries);
        if (directives.Contains("no-cache", StringComparer.OrdinalIgnoreCase))
        {
            return true;
        }

        return bool.TryParse(value.FirstOrDefault(), out var noCache) ? noCache : defaultValue;
    }

    private static bool TryParseHeaderInt(HttpRequest request, string headerName, int defaultValue, out int parsed)
    {
        if (!request.Headers.TryGetValue(headerName, out var value))
        {
            parsed = defaultValue;
            return true;
        }

        return int.TryParse(value.FirstOrDefault(), out parsed);
    }

    // 取出下一頁令牌中的 SequenceId；沒有令牌代表第一頁，格式錯誤回傳 false
    private static bool TryDecodePageToken(string? nextToken, out long lastSequenceId)
    {
        lastSequenceId = 0;
        if (string.IsNullOrEmpty(nextToken))
        {
            return true;
        }

        try
        {
            var json = Encoding.UTF8.GetString(Convert.FromBase64String(nextToken));
            return JsonNode.Parse(json) is JsonObject jsonObject
                   && jsonObject["lastSequenceId"] is JsonValue value
                   && value.TryGetValue(out lastSequenceId)
                   && lastSequenceId > 0;
        }
        // ArgumentException：重複的屬性名稱；InvalidOperationException：屬性名稱含不成對的代理字元
        catch (Exception ex) when (ex is FormatException or JsonException or ArgumentException
                                       or InvalidOperationException)
        {
            return false;
        }
    }

    private static Result<T, Failure> ValidationFailure<T>(string message, string? traceId) =>
        Result.Failure<T, Failure>(new Failure
        {
            Code = nameof(FailureCode.ValidationError),
            Message = message,
            TraceId = traceId
        });
}
