# Handler 最佳實踐詳解

## Handler 層的職責與定位

Handler 層是業務邏輯的核心，位於 Controller 和 Repository 之間，負責：
- 實作業務規則
- 協調多個 Repository
- 處理業務邏輯錯誤

## Result Pattern 詳解

### 為什麼使用 Result Pattern？

**問題：傳統例外處理的缺點**
- 業務錯誤和系統錯誤混在一起
- 難以追蹤錯誤流程
- 效能開銷（例外拋出成本高）
- 無法在編譯時檢查錯誤處理

**解決：Result Pattern**
- 明確區分成功與失敗路徑
- 強制處理錯誤（編譯時檢查）
- 更好的效能（無例外拋出）
- 更清晰的業務邏輯

### Result Pattern 實作範例

見 [handler SKILL 的核心模式](../SKILL.md#核心模式)。

## 交易與例外

Handler 不開交易、不捕捉例外：

- [交易管理](../../ef-core/SKILL.md#4-交易管理)
- [捕捉例外的規則](../../error-handling/SKILL.md#捕捉例外的規則)

## CancellationToken 最佳實踐

### 為什麼需要 CancellationToken？

- 支援請求取消（使用者關閉瀏覽器）
- 支援逾時控制
- 釋放資源，避免浪費

### 使用原則

```csharp
// ✅ 正確：所有非同步方法都支援 CancellationToken
public async Task<Result<T, Failure>> OperationAsync(
    Request request,
    CancellationToken cancellationToken = default)
{
    // 傳遞給所有非同步呼叫
    var result1 = await repository.Method1Async(..., cancellationToken);
    var result2 = await repository.Method2Async(..., cancellationToken);
    var result3 = await externalService.CallAsync(..., cancellationToken);

    return Result.Success<T, Failure>(...);
}

// ❌ 錯誤：忘記傳遞 CancellationToken
public async Task<Result<T, Failure>> OperationAsync(
    Request request,
    CancellationToken cancellationToken = default)
{
    var result = await repository.MethodAsync(...); // 缺少 cancellationToken
    return Result.Success<T, Failure>(...);
}
```

## 不可變物件與 TraceContext

用 `IContextGetter<TraceContext>` 取得 `TraceId` 與 `UserId`，見 [TraceContext 管理](../../middleware/references/tracecontext-management.md)。

## 錯誤處理分層策略

分層職責見 [error-handling SKILL](../../error-handling/SKILL.md#分層錯誤處理)。

### 業務失敗範例

```csharp
if (stock < requestQuantity)
{
    return Result.Failure<OrderResponse, Failure>(new Failure
    {
        Code = nameof(FailureCode.InvalidOperation),
        Message = $"庫存不足，可用庫存：{stock}，需求數量：{requestQuantity}",
        TraceId = traceContextGetter.Get()?.TraceId,
        Data = new { availableStock = stock, requestedQuantity = requestQuantity, productId }
    });
}
```

## 效能最佳化建議

N+1、`AsNoTracking`、批次寫入見[查詢最佳化](../../ef-core/references/query-optimization.md)。

## 測試策略

見[測試替身規則](../../bdd-testing/SKILL.md#測試替身規則)。

## 常見陷阱

### 過度設計

```csharp
// ❌ 過度設計：簡單操作不需要複雜的模式
public async Task<Result<Member, Failure>> GetByIdAsync(Guid id, CancellationToken ct)
{
    var validator = new IdValidator();
    var validationResult = validator.Validate(id);
    if (!validationResult.IsValid)
        return Failure;

    var cacheKey = $"member:{id}";
    var cached = await cache.GetAsync(cacheKey);
    if (cached != null) return cached;

    // 實際上簡單查詢即可...
}

// ✅ 簡潔實作
public async Task<Result<Member, Failure>> GetByIdAsync(Guid id, CancellationToken ct)
{
    return await repository.GetByIdAsync(id, ct);
}
```

## 參考資源

- [CSharpFunctionalExtensions 官方文件](https://github.com/vkhorikov/CSharpFunctionalExtensions)
- [Result Pattern 最佳實踐](https://enterprisecraftsmanship.com/posts/functional-c-handling-failures-input-errors/)
- [EF Core 效能最佳化](https://learn.microsoft.com/ef/core/performance/)
