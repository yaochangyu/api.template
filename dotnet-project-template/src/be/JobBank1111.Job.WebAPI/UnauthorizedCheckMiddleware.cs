using JobBank1111.Infrastructure.TraceContext;
using Microsoft.AspNetCore.Authorization;

namespace JobBank1111.Job.WebAPI;

public class UnauthorizedCheckMiddleware(RequestDelegate next)
{
    public async Task Invoke(HttpContext httpContext)
    {
        var allowAnonymous = httpContext.GetEndpoint()?.Metadata.GetMetadata<IAllowAnonymous>() != null;
        if (!allowAnonymous && httpContext.User.Identity?.IsAuthenticated != true)
        {
            var traceId = httpContext.RequestServices
                .GetService<IContextGetter<TraceContext>>()?.Get()?.TraceId
                ?? httpContext.TraceIdentifier;

            httpContext.Response.StatusCode = StatusCodes.Status401Unauthorized;
            await httpContext.Response.WriteAsJsonAsync(new Failure
            {
                Code = nameof(FailureCode.Unauthorized),
                Message = "not login",
                TraceId = traceId
            }, httpContext.RequestAborted);
            return;
        }

        await next.Invoke(httpContext);
    }
}
