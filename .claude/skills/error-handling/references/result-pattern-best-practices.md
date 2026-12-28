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
