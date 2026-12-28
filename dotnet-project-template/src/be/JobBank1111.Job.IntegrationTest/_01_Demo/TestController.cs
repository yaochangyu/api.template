using Microsoft.AspNetCore.Mvc;

namespace JobBank1111.Job.WebAPI.IntegrationTest._01_Demo;

[ApiController]
public class TestController : ControllerBase
{
    [HttpGet]
    [Route("api/v1/tests")]
    public async Task<ActionResult> GetTests([FromQuery] string description,
                                             [FromQuery] string userId,
                                             CancellationToken cancel = default)
    {
        return this.Ok(new { description, userId });
    }

    /// <summary>
    /// 示範／測試用：觸發未處理例外，供整合測試驗證
    /// ExceptionHandlingMiddleware 在非 Development 環境不回傳例外原文（D5）
    /// </summary>
    [HttpGet]
    [Route("api/v1/tests:throw")]
    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Performance",
        "CA1822:Mark members as static",
        Justification = "ASP.NET Core MVC controller action method must be an instance method.")]
    public ActionResult ThrowException()
    {
        throw new InvalidOperationException("敏感內部錯誤：Server=db;Password=secret");
    }
}