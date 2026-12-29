---
name: error-handling
description: 錯誤處理與 Result Pattern 技能，協助開發者實作統一的錯誤處理機制，包含 Result Pattern 應用、Failure 物件建立與分層錯誤處理策略。
---

### ⚠️ 前置條件
本 SKILL 須搭配閱讀：[開發規則](../../development-rules.md)

# Error Handling Skill

## 描述
錯誤處理與 Result Pattern 技能，協助開發者實作統一的錯誤處理機制，包含 Result Pattern 應用、Failure 物件建立與分層錯誤處理。

## 職責
- Result Pattern 應用指導
- Failure 物件建立與封裝
- FailureCode 映射至 HTTP 狀態碼
- 分層錯誤處理策略

## 注意事項

### Error Handling 與 API 開發流程無關

錯誤處理是跨層級的通用模式，不受「API First vs Code First」選擇影響：
- **API First**：Controller 實作自動產生的介面 → 使用 Result Pattern
- **Code First**：Controller 直接實作 → 使用 Result Pattern
- **結果**：錯誤處理代碼完全相同

因此本 SKILL 未區分 API 開發流程，所有 Result Pattern 與錯誤處理指導均適用於兩種方式。

👉 **API 開發流程選擇** → 參考 [`/api-development` SKILL](../api-development/SKILL.md)

## 核心原則

### Result Pattern
使用 `CSharpFunctionalExtensions` 套件，統一錯誤處理：
```csharp
public async Task<Result<TSuccess, Failure>> MethodAsync(...)
{
    // 成功路徑
    return Result.Success<TSuccess, Failure>(data);

    // 失敗路徑
    return Result.Failure<TSuccess, Failure>(new Failure { ... });
}
```

### Failure 與 FailureCode

定義以程式為準，不在指南複製：

- [Failure.cs](../../../dotnet-project-template/src/be/JobBank1111.Job.WebAPI/Failure.cs)：`Code`、`Message`、`Data`、`TraceId`、`Exception`（不序列化）、`Details`
- [FailureCode.cs](../../../dotnet-project-template/src/be/JobBank1111.Job.WebAPI/FailureCode.cs)
- [FailureCodeMapper.cs](../../../dotnet-project-template/src/be/JobBank1111.Job.WebAPI/FailureCodeMapper.cs)：`GetHttpStatusCode`。未列入對照表的錯誤碼一律回 500，新增錯誤碼時要一併加對照

## 捕捉例外的規則

本節是捕捉例外的唯一說明處。

1. 只捕捉預期的例外（例如並行衝突、唯一鍵重複），轉成 `Failure` 並把原始例外放進 `Failure.Exception`。`Failure.Data` 會回傳給呼叫端，不放請求內容或資料庫查到的資料。
2. 其他例外不捕捉（不寫 `catch (Exception)` 或沒有型別的 `catch`），交給 [ExceptionHandlingMiddleware](../../../dotnet-project-template/src/be/JobBank1111.Job.WebAPI/ExceptionHandlingMiddleware.cs)，由它記錄一次並回 500。
3. 沒有全域處理的進入點（背景工作、程式啟動）可自行捕捉並記錄。
4. 清理後以 `throw;` 原樣重拋可以；不在 `catch` 裡記錄後又重拋。
5. 附帶工作（失敗也不改變主操作結果或回應，例如寄信成功後的斷線、記錄請求參數）可捕捉所有例外，但必須記錄；`try` 只包附帶工作，不得包住主操作。
6. 預期的業務失敗用 `Result` 回傳，不拋例外。

```csharp
// Repository：只捕捉預期的例外
public async Task<Result<int, Failure>> InsertAsync(InsertMemberRequest request,
    CancellationToken cancel = default)
{
    await using var dbContext = await dbContextFactory.CreateDbContextAsync(cancel);
    dbContext.Members.Add(ToEntity(request));
    try
    {
        return Result.Success<int, Failure>(await dbContext.SaveChangesAsync(cancel));
    }
    // 2601 / 2627 是 SQL Server 的唯一鍵重複錯誤碼；欄位必須有唯一索引才會發生
    // 主鍵重複也是 2627，所以要再比對索引名稱
    // Email 唯一索引須命名為 UX_Member_Email；比對時保留單引號，因為訊息也會帶出重複的鍵值
    // 英文與繁體中文登入成立；其他語言請在連線字串指定 Current Language=us_english
    // PostgreSQL 改用：ex.InnerException is PostgresException
    //   { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: "UX_Member_Email" }
    catch (DbUpdateException ex) when (ex.InnerException is SqlException { Number: 2601 or 2627 } sql
                                       && sql.Message.Contains("'UX_Member_Email'"))
    {
        return Result.Failure<int, Failure>(new Failure
        {
            Code = nameof(FailureCode.DuplicateEmail),
            Message = "Email 重複",
            TraceId = contextGetter.Get()?.TraceId,
            Exception = ex
        });
    }
}
```

並行衝突捕捉 `DbUpdateConcurrencyException`，對應 `FailureCode.DbConcurrency`。它繼承 `DbUpdateException`，兩者都要捕捉時寫在前面。

## 分層錯誤處理

| 層 | 做什麼 |
|----|--------|
| Repository | 依[上面的規則](#捕捉例外的規則)把預期的例外轉成 `Failure` |
| Handler | 回傳業務失敗、轉發 Repository 的 `Failure`；不捕捉主操作的例外（附帶工作除外） |
| Controller | 用 `result.ToActionResult()` 或 `result.ToFailureResult()`（[ActionResult.cs](../../../dotnet-project-template/src/be/JobBank1111.Job.WebAPI/ActionResult.cs)）轉成 HTTP 回應 |
| Middleware | 記錄未捕捉的例外並回 500 |

日誌要在哪裡記，見[日誌規則](../middleware/references/middleware-architecture.md#日誌規則)。

## 參考文件
- [Result Pattern 最佳實踐](./references/result-pattern-best-practices.md)

## 實作範例

```bash
node .claude/skills/shared/FileResolver.js get-content \
  dotnet-project-template/src/be/JobBank1111.Job.WebAPI/Failure.cs
```
