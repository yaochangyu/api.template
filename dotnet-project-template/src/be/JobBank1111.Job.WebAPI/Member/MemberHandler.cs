using CSharpFunctionalExtensions;
using JobBank1111.Infrastructure.TraceContext;

namespace JobBank1111.Job.WebAPI.Member;

public class MemberHandler(
    MemberRepository repository,
    IContextGetter<TraceContext?> traceContextGetter)
{
    public async Task<Result<Member, Failure>>
        InsertAsync(InsertMemberRequest request,
                    CancellationToken cancel = default)
    {
        var queryResult = await repository.QueryEmailAsync(request.Email, cancel);
        if (queryResult.IsFailure)
        {
            return Result.Failure<Member, Failure>(queryResult.Error);
        }

        var srcMember = queryResult.Value;

        //前置條件檢查
        var validateResult = ValidateEmail(srcMember);
        if (validateResult.IsFailure)
        {
            return Result.Failure<Member, Failure>(validateResult.Error);
        }

        return await repository.InsertAsync(request, cancel);
    }

    // 檢查是否有重複的 Email：資料庫查得到就是重複，比對規則以資料庫定序為準
    private Result<Member?, Failure> ValidateEmail(Member? src)
    {
        if (src == null)
        {
            return Result.Success<Member?, Failure>(null);
        }

        var traceContext = traceContextGetter.Get();
        return Result.Failure<Member?, Failure>(new Failure
        {
            Code = nameof(FailureCode.DuplicateEmail),
            Message = "Email 重複",
            TraceId = traceContext?.TraceId
        });
    }

    public async Task<Result<PaginatedList<GetMemberResponse>, Failure>>
        GetMemberOffsetAsync(int pageIndex, int pageSize, bool noCache = true, CancellationToken cancel = default)
    {
        var result = await repository.GetMemberOffsetAsync(pageIndex, pageSize, noCache, cancel);
        return result;
    }

    public async Task<Result<CursorPaginatedList<GetMemberResponse>, Failure>>
        GetMembersCursorAsync(int pageSize, long lastSequenceId, CancellationToken cancel = default)
    {
        var result = await repository.GetMembersCursorAsync(pageSize, lastSequenceId, cancel);
        return result;
    }
}
