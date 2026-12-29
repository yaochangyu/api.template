---
name: handler
description: 寫或改 Handler（業務邏輯層）時用：回傳 Result、協調 Repository、CancellationToken 與 TraceContext。
---

# Handler

位置 `src/be/JobBank1111.Job.WebAPI/{功能}/{功能}Handler.cs`，在 [Program.cs](../../../src/be/JobBank1111.Job.WebAPI/Program.cs) 以 `AddScoped` 註冊。實例：[MemberHandler.cs](../../../src/be/JobBank1111.Job.WebAPI/Member/MemberHandler.cs)。

## 規則

條文在 [CODING_STANDARDS.md](../../../CODING_STANDARDS.md)（A2、E1、E2、L1、T3、S1～S4），寫 Handler 時的重點：

- 主建構函式注入 Repository；不注入 DbContext 或 `IDbContextFactory`，不使用 HTTP 型別。
- 回傳 `Result<T, Failure>`（CSharpFunctionalExtensions）。業務失敗建立 `Failure`，Repository 的失敗原樣轉發。
- 不開交易。要一起成敗的寫入交給同一個 Repository 方法。
- 不捕捉主操作的例外、不寫日誌。附帶工作（失敗也不改變結果，例如寄通知後的斷線）例外：`try` 只包附帶工作，捕捉後記錄一次，見[捕捉例外的規則](../error-handling/SKILL.md#捕捉例外的規則)。

## 非同步

所有 I/O 用非同步版本；每個非同步方法接收 `CancellationToken` 並傳到每個下游呼叫；不用 `.Result`、`.Wait()`。

## 寫法

Repository 查無資料回 `null`，「查無」是不是錯誤由 Handler 決定：

```csharp
public async Task<Result<Member, Failure>> RenameAsync(string id, string name,
    CancellationToken cancel = default)
{
    var result = await repository.RenameAsync(id, name, cancel);
    if (result.IsFailure)
    {
        return Result.Failure<Member, Failure>(result.Error);
    }

    if (result.Value == null)
    {
        return Result.Failure<Member, Failure>(new Failure
        {
            Code = nameof(FailureCode.MemberNotFound),
            Message = "查無會員",
            TraceId = traceContextGetter.Get()?.TraceId
        });
    }

    return Result.Success<Member, Failure>(result.Value);
}
```

`MemberNotFound` 是新錯誤碼，加法見[新增錯誤碼](../error-handling/SKILL.md#新增錯誤碼)；`repository.RenameAsync` 見 [repository-design](../repository-design/SKILL.md#寫法)。

## TraceContext

需要 `TraceId` 或 `UserId` 時注入 `IContextGetter<TraceContext>`，在方法內呼叫 `Get()`（不要在建構函式取值存欄位）。回傳的 `Failure` 一律帶 `TraceId`。生命週期見 [middleware](../middleware/SKILL.md#tracecontext)。

需要現在時間或新識別碼時注入 `TimeProvider`、`IUuidProvider`，測試才換得掉。
