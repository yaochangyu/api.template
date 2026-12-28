using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using CSharpFunctionalExtensions;
using JobBank1111.Infrastructure;
using JobBank1111.Infrastructure.TraceContext;
using JobBank1111.Job.DB;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Distributed;
using StackExchange.Redis;

namespace JobBank1111.Job.WebAPI.Member;

public class MemberRepository(
    ILogger<MemberRepository> logger,
    IContextGetter<TraceContext> contextGetter,
    IDbContextFactory<MemberDbContext> dbContextFactory,
    TimeProvider timeProvider,
    IUuidProvider uuidProvider,
    IDistributedCache cache,
    JsonSerializerOptions jsonSerializerOptions)
{
    // Email 唯一索引（或唯一條件約束）的約定名稱，資料庫須以此名稱建立
    private const string EmailUniqueIndexName = "UX_Member_Email";

    // 分頁快取鍵帶版本，新增會員時換版本，讓所有分頁一次失效
    private const string PagesVersionKey = $"{nameof(CacheKeys.MemberData)}:version";
    private static readonly TimeSpan PagesTtl = TimeSpan.FromMinutes(5); //最好從組態設定讀取

    public async Task<Result<int, Failure>> InsertAsync(InsertMemberRequest request,
        CancellationToken cancel = default)
    {
        try
        {
            var now = timeProvider.GetUtcNow();
            var traceContext = contextGetter.Get();
            var userId = traceContext?.UserId;
            await using var dbContext = await dbContextFactory.CreateDbContextAsync(cancel);
            var toDb = new DB.Member
            {
                Id = uuidProvider.NewId(),
                Name = request.Name,
                Age = request.Age,
                Email = request.Email,
                CreatedAt = now,
                CreatedBy = userId,
                ChangedAt = now,
                ChangedBy = userId
            };
            var entityEntry = dbContext.Members.Add(toDb);
            var affectedRows = await dbContext.SaveChangesAsync(cancel);
            await InvalidatePagesAsync();
            return Result.Success<int, Failure>(affectedRows);
        }
        catch (DbUpdateConcurrencyException ex)
        {
            var traceContext = contextGetter.Get();
            var failure = new Failure
            {
                Code = nameof(FailureCode.DbConcurrency),
                Message = "資料衝突，請稍後再試",
                Exception = ex,
                TraceId = traceContext.TraceId
            };
            return Result.Failure<int, Failure>(failure);
        }
        catch (DbUpdateException ex) when (IsEmailUniqueViolation(ex))
        {
            var traceContext = contextGetter.Get();
            var failure = new Failure
            {
                Code = nameof(FailureCode.DuplicateEmail),
                Message = "Email 重複",
                Exception = ex,
                TraceId = traceContext.TraceId
            };
            return Result.Failure<int, Failure>(failure);
        }
    }

    private async Task InvalidatePagesAsync()
    {
        try
        {
            // 版本的有效時間要比分頁長：版本過期退回 "0" 時，舊的 "0" 分頁必定已過期
            await cache.SetStringAsync(PagesVersionKey, Guid.NewGuid().ToString("N"),
                new DistributedCacheEntryOptions { AbsoluteExpirationRelativeToNow = PagesTtl * 2 },
                CancellationToken.None);
        }
        // 資料已寫入，失效失敗不可回報新增失敗；最壞情況是分頁舊到 PagesTtl 為止
        catch (Exception ex) when (ex is RedisException or RedisTimeoutException)
        {
            logger.LogWarning("分頁快取失效失敗 {ExceptionType} {TraceId}",
                ex.GetType().Name, contextGetter.Get()?.TraceId);
        }
    }

    // 2601：唯一索引、2627：唯一條件約束或主鍵。訊息中帶單引號的名稱才是違反的索引，
    // 重複的鍵值也會出現在訊息裡，所以不可只比對名稱字樣
    // 依賴訊息以直式單引號標示名稱，英文與繁體中文登入成立；
    // 其他語言請在連線字串指定 Current Language=us_english
    private static bool IsEmailUniqueViolation(DbUpdateException exception) =>
        exception.InnerException is SqlException { Number: 2601 or 2627 } sqlException
        && sqlException.Message.Contains($"'{EmailUniqueIndexName}'");

    public async Task<Result<Member, Failure>> QueryEmailAsync(string email,
        CancellationToken cancel = default)
    {
        await using var dbContext = await dbContextFactory.CreateDbContextAsync(cancel);
        var query = dbContext.Members
            .Where(p => p.Email == email)
            .Select(p => new Member
            {
                Id = p.Id,
                Name = p.Name,
                Age = p.Age,
                Email = p.Email,
                CreatedAt = p.CreatedAt,
                CreatedBy = p.CreatedBy,
                ChangedAt = p.ChangedAt,
                ChangedBy = p.ChangedBy
            });

        var result = await query.TagWith($"{nameof(MemberRepository)}.{nameof(this.QueryEmailAsync)}")
            .AsNoTracking()
            .FirstOrDefaultAsync(cancel);
        return Result.Success<Member, Failure>(result);
    }

    public async Task<Result<PaginatedList<GetMemberResponse>, Failure>>
        GetMemberOffsetAsync(int pageIndex, int pageSize, bool noCache = false, CancellationToken cancel = default)
    {
        PaginatedList<GetMemberResponse> result;
        // 版本須在查資料庫之前取得：查詢期間若有人新增，舊資料只會寫進舊版本的鍵
        var version = await cache.GetStringAsync(PagesVersionKey, cancel) ?? "0";
        var key = $"{nameof(CacheKeys.MemberData)}:{version}:{pageIndex}:{pageSize}";
        string cachedData = null;
        if (noCache == false) // 如果有快取，就從快取撈資料
        {
            cachedData = await cache.GetStringAsync(key, cancel);
            if (cachedData != null)
            {
                result = JsonSerializer.Deserialize<PaginatedList<GetMemberResponse>>(
                    cachedData, jsonSerializerOptions);
                return Result.Success<PaginatedList<GetMemberResponse>, Failure>(result);
            }
        }

        await using var dbContext = await dbContextFactory.CreateDbContextAsync(cancel);

        var selector = dbContext.Members
            .Select(p => new GetMemberResponse { Id = p.Id, Name = p.Name, Age = p.Age, Email = p.Email })
            .AsNoTracking();

        var totalCount = await selector.CountAsync(cancel);
        var paging = selector.OrderBy(p => p.Id)
            .Skip(pageIndex * pageSize)
            .Take(pageSize);
        var data = await paging
            .TagWith($"{nameof(MemberRepository)}.{nameof(this.GetMemberOffsetAsync)}")
            .ToListAsync(cancel);
        result = new PaginatedList<GetMemberResponse>(data, pageIndex, pageSize, totalCount);
        cachedData = JsonSerializer.Serialize(result, jsonSerializerOptions);
        await cache.SetStringAsync(key, cachedData,
            new DistributedCacheEntryOptions
            {
                AbsoluteExpirationRelativeToNow = PagesTtl
            }, cancel);

        return Result.Success<PaginatedList<GetMemberResponse>, Failure>(result);
    }

    public async Task<Result<CursorPaginatedList<GetMemberResponse>, Failure>>
        GetMembersCursorAsync(int pageSize,
            string nextPageToken,
            bool noCache = true,
            CancellationToken cancel = default)
    {
        if (TryDecodePageToken(nextPageToken, out var lastSequenceId) == false)
        {
            var failure = new Failure
            {
                Code = nameof(FailureCode.ValidationError),
                Message = "下一頁令牌格式錯誤",
                TraceId = contextGetter.Get().TraceId
            };
            return Result.Failure<CursorPaginatedList<GetMemberResponse>, Failure>(failure);
        }

        // if (noCache) 永遠撈新的資料
        // else 撈快取的資料
        await using var dbContext = await dbContextFactory.CreateDbContextAsync(cancel);
        var query = dbContext.Members
            .Select(p => p)
            .AsNoTracking();
        if (lastSequenceId > 0)
        {
            query = query.Where(p => p.SequenceId > lastSequenceId);
        }

        query = query.OrderBy(p => p.SequenceId).Take(pageSize + 1);
        var selector =
            query.Select(p => new GetMemberResponse
            {
                Id = p.Id,
                Name = p.Name,
                Age = p.Age,
                Email = p.Email,
                SequenceId = p.SequenceId
            });
        var results = await selector
            .TagWith($"{nameof(MemberRepository)}.{nameof(this.GetMembersCursorAsync)}")
            .ToListAsync(cancel);

        // 是否有下一頁
        var hasNextPage = results.Count > pageSize;

        // 最後一頁不回傳令牌
        nextPageToken = null;

        if (hasNextPage)
        {
            // 有下一頁，刪除最後一筆
            results.RemoveAt(results.Count - 1);

            // 產生下一頁的令牌
            var after = results.LastOrDefault();
            if (after != null)
            {
                nextPageToken = EncodePageToken(after.SequenceId);
            }
        }

        var result = new CursorPaginatedList<GetMemberResponse>(results, nextPageToken, null);
        return Result.Success<CursorPaginatedList<GetMemberResponse>, Failure>(result);
    }

    // 將 SequenceId 轉換為下一頁的令牌
    private static string EncodePageToken(long? lastSequenceId)
    {
        var json = JsonSerializer.Serialize(new { lastSequenceId });
        return Convert.ToBase64String(Encoding.UTF8.GetBytes(json));
    }

    // 取出下一頁令牌中的 SequenceId；沒有令牌代表第一頁，格式錯誤回傳 false
    private static bool TryDecodePageToken(string nextToken, out long lastSequenceId)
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
}
