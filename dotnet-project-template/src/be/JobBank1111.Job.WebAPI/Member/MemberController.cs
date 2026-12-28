using CSharpFunctionalExtensions;
using JobBank1111.Infrastructure.TraceContext;
using JobBank1111.Job.WebAPI.Contract;
using Microsoft.AspNetCore.Mvc;

namespace JobBank1111.Job.WebAPI.Member;

[ApiController]
public class MemberController(
    MemberHandler memberHandler,
    IHttpContextAccessor httpContextAccessor,
    IContextGetter<TraceContext> traceContextGetter
) : ControllerBase
{
    [HttpGet("api/v2/members:cursor")]
    public async Task<ActionResult<GetMemberResponseCursorPaginatedList>> GetMembersCursorAsync(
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

    [HttpGet("api/v2/members:offset")]
    public async Task<ActionResult<GetMemberResponsePaginatedList>> GetMemberOffsetAsync(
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

    [HttpPost("api/v2/members")]
    public async Task<IActionResult> InsertMemberAsync(Contract.InsertMemberRequest body,
        CancellationToken cancellationToken = default)
    {
        var result = await memberHandler.InsertAsync(
            new InsertMemberRequest { Email = body.Email, Name = body.Name, Age = body.Age }, cancellationToken);

        if (result.IsFailure)
        {
            return result.ToFailureResult();
        }

        return new NoContentResult();
    }
}
