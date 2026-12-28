using CSharpFunctionalExtensions;
using Microsoft.AspNetCore.Mvc;

namespace JobBank1111.Job.WebAPI.IntegrationTest._02_Member;

/// <summary>
/// 測試用端點：讓每個 FailureCode 都經由產品的 ToActionResult 走真實管線輸出
/// （部分代碼目前沒有任何產品路徑會回傳）。
/// </summary>
[ApiController]
public class FailureCodeTestController : ControllerBase
{
    [HttpGet("api/v1/tests:failure")]
    public ActionResult GetFailure([FromQuery] string code)
    {
        return Result.Failure<string, Failure>(new Failure(code, "test")).ToActionResult();
    }
}
