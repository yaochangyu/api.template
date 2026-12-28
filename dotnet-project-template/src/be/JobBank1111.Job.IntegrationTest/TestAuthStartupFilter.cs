using System.Security.Claims;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;

namespace JobBank1111.Job.WebAPI.IntegrationTest;

/// <summary>
/// 測試用啟動過濾器：在請求管線最前端注入已驗證身分，模擬已登入的使用者
/// </summary>
public sealed class TestAuthStartupFilter(string userId) : IStartupFilter
{
    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
    {
        app.Use((ctx, nextMiddleware) =>
        {
            var identity = new ClaimsIdentity(
                [new Claim(ClaimTypes.NameIdentifier, userId), new Claim(ClaimTypes.Name, userId)],
                "TestScheme");
            ctx.User = new ClaimsPrincipal(identity);
            return nextMiddleware();
        });
        next(app);
    };
}
