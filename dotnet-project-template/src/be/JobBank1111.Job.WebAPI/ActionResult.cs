using CSharpFunctionalExtensions;
using Microsoft.AspNetCore.Mvc;

namespace JobBank1111.Job.WebAPI;

public class ActionResult<TSuccess, TFailure>(Result<TSuccess, TFailure> result) : ActionResult
    where TFailure : class
{
    public override async Task ExecuteResultAsync(ActionContext context)
    {
        if (result.IsFailure && result.Error is Failure failure && failure.Exception != null)
        {
            // 預期例外轉 Failure 時在此記一次 Warning（錯誤碼、例外型別、TraceId），不記完整例外訊息（L1/L2）
            var logger = context.HttpContext.RequestServices
                .GetService<ILogger<ActionResult<TSuccess, TFailure>>>();
            logger?.LogWarning(
                "預期例外已轉為失敗回應 {ErrorCode} {ExceptionType} {TraceId}",
                failure.Code,
                failure.Exception.GetType().Name,
                failure.TraceId);
        }

        var objectResult = result.IsSuccess
            ? CreateSuccessResult(result.Value)
            : CreateFailureResult(result.Error);

        await objectResult.ExecuteResultAsync(context);
    }

    public ObjectResult CreateSuccessResult(TSuccess value)
    {
        return new ObjectResult(value) { StatusCode = StatusCodes.Status200OK };
    }

    public ObjectResult CreateFailureResult(TFailure error)
    {
        if (error is Failure failure)
        {
            var statusCode = FailureCodeMapper.GetHttpStatusCode(failure);
            return new ObjectResult(error) { StatusCode = (int)statusCode };
        }

        return new ObjectResult(error) { StatusCode = StatusCodes.Status500InternalServerError };
    }
}

public static class ResultExtensions
{
    public static ActionResult<TSuccess, TFailure> ToActionResult<TSuccess, TFailure>(
        this Result<TSuccess, TFailure> result)
        where TFailure : class
    {
        return new ActionResult<TSuccess, TFailure>(result);
    }

    public static ActionResult<TSuccess, TFailure> ToFailureResult<TSuccess, TFailure>(
        this Result<TSuccess, TFailure> result)
        where TFailure : class
    {
        return new ActionResult<TSuccess, TFailure>(result);
    }
}
