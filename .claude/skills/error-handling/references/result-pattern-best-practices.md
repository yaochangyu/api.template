# Result Pattern 最佳實踐

## 核心概念

Result Pattern 使用 `Result<TSuccess, TFailure>` 取代異常拋出，提供：
- ✅ 強型別錯誤處理
- ✅ 函式簽名明確表達可能失敗
- ✅ 編譯時檢查（不會遺漏錯誤處理）
- ✅ 更好的 composability

## 分層應用

各層職責與捕捉例外的範例見 [error-handling SKILL](../SKILL.md#分層錯誤處理)。

```csharp
// Handler：回傳業務失敗、轉發 Repository 錯誤，不寫 try/catch
var insertResult = await repository.InsertAsync(request, cancel);
if (insertResult.IsFailure)
{
    return Result.Failure<Member, Failure>(insertResult.Error);
}

// Controller：由 ToFailureResult 依 FailureCodeMapper 決定狀態碼
if (result.IsFailure)
{
    return result.ToFailureResult();
}
```

## 輸入驗證失敗

格式驗證（必填、長度、格式）在 Controller 邊界以 FluentValidation 處理，業務規則在 Handler。`validator` 是注入的 `IValidator<InsertMemberRequest>`（需自行撰寫並註冊，範本尚無實例）。

```csharp
var v = await validator.ValidateAsync(request, cancel);
if (!v.IsValid)
{
    // 這裡還沒有 Result 可轉換，直接回 400（與 FailureCodeMapper 的 ValidationError 一致）
    return BadRequest(new Failure
    {
        Code = nameof(FailureCode.ValidationError),
        Message = "輸入格式錯誤",
        TraceId = contextGetter.Get()?.TraceId,
        // 只回欄位名稱；預設錯誤訊息可能帶有使用者輸入的值
        Details = v.Errors
            .Select(e => new Failure(nameof(FailureCode.ValidationError), e.PropertyName))
            .ToList()
    });
}
```

## 常見錯誤模式

### ❌ 錯誤 1：在 Handler、Repository 記錄日誌
見[日誌規則](../../middleware/references/middleware-architecture.md#日誌規則)。

### ❌ 錯誤 2：丟棄原始異常
```csharp
new Failure { Code = nameof(FailureCode.DbConcurrency) }  // ❌ 由例外轉來卻沒有 Exception
```

### ❌ 錯誤 3：捕捉所有 Exception
```csharp
catch (Exception ex) { ... }  // ❌ 太寬泛
```
見[捕捉例外的規則](../SKILL.md#捕捉例外的規則)。

### ❌ 錯誤 4：在業務邏輯層拋出異常
```csharp
throw new InvalidOperationException("...");  // ❌
```
使用 Result Pattern 回傳錯誤。

## 型別安全檢查清單

- [ ] 預期可能失敗的方法回傳 `Result<T, Failure>`
- [ ] 只捕捉預期例外，原始例外保存在 `Failure.Exception`
- [ ] Controller 使用 `ToActionResult` / `ToFailureResult`
- [ ] 所有 Failure 都包含 TraceId
