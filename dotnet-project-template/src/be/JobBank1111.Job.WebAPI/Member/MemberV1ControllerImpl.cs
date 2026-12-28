using CSharpFunctionalExtensions;
using JobBank1111.Infrastructure.TraceContext;
using JobBank1111.Job.WebAPI.Contract;
using Microsoft.AspNetCore.Mvc;

namespace JobBank1111.Job.WebAPI.Member;

public class MemberV1ControllerImpl(
    MemberHandler memberHandler,
    IHttpContextAccessor httpContextAccessor,
    IContextGetter<TraceContext> traceContextGetter
) : IMemberV1Controller
{
    public async Task<ActionResult<GetMemberResponseCursorPaginatedList>> GetMemberCursorV1Async(
        CancellationToken cancellationToken = default)
    {
        var request = httpContextAccessor.HttpContext!.Request;
        var paging = request.TryGetCursorPaging(traceContextGetter.Get()?.TraceId);
        if (paging.IsFailure)
        {
            return Result.Failure<GetMemberResponseCursorPaginatedList, Failure>(paging.Error).ToFailureResult();
        }

        var (pageSize, lastSequenceId) = paging.Value;
        var result = await memberHandler.GetMembersCursorAsync(pageSize, lastSequenceId, cancellationToken);
        return result.ToActionResult();
    }

    public async Task<ActionResult<GetMemberResponsePaginatedList>> GetMemberOffsetV1Async(
        CancellationToken cancellationToken = default)
    {
        var request = httpContextAccessor.HttpContext!.Request;
        var paging = request.TryGetOffsetPaging(traceContextGetter.Get()?.TraceId);
        if (paging.IsFailure)
        {
            return Result.Failure<GetMemberResponsePaginatedList, Failure>(paging.Error).ToFailureResult();
        }

        var (pageIndex, pageSize) = paging.Value;
        var noCache = request.GetNoCache();
        var result = await memberHandler.GetMemberOffsetAsync(pageIndex, pageSize, noCache, cancellationToken);
        return result.ToActionResult();
    }

    public async Task<ActionResult<Contract.InsertMemberResponse>> InsertMemberV1Async(
        Contract.InsertMemberRequest body,
        CancellationToken cancellationToken = default)
    {
        var result = await memberHandler.InsertAsync(
            new InsertMemberRequest { Email = body.Email, Name = body.Name, Age = body.Age }, cancellationToken);

        if (result.IsFailure)
        {
            return Result.Failure<Contract.InsertMemberResponse, Failure>(result.Error).ToFailureResult();
        }

        var member = result.Value;
        return Result.Success<Contract.InsertMemberResponse, Failure>(new Contract.InsertMemberResponse
        {
            Id = member.Id,
            Name = member.Name,
            Age = member.Age,
            Email = member.Email,
            CreatedAt = member.CreatedAt,
            CreatedBy = member.CreatedBy,
            ChangedAt = member.ChangedAt,
            ChangedBy = member.ChangedBy
        }).ToActionResult();
    }
}
