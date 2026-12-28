using Microsoft.AspNetCore.Mvc;

namespace JobBank1111.Job.WebAPI.Contract;

/// <summary>
/// 為 NSwag 自動產生的 MemberV1Controller 補上 [ApiController]，
/// 使模型驗證失敗時走統一的 InvalidModelStateResponseFactory 回傳 400 ValidationError
/// </summary>
[ApiController]
public partial class MemberV1Controller
{
}
