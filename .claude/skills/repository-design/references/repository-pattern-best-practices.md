# Repository 實作規則

用哪一種劃分方式（資料表導向／需求導向／混合）見 [repository-design SKILL](../SKILL.md#決策檢查清單)。

## Repository 負責什麼

- 資料存取與查詢封裝（EF Core 操作）。
- 要一起成功或失敗的多表寫入與其交易，見[交易管理](../../ef-core/SKILL.md#4-交易管理)。
- 把預期的資料庫例外轉成 `Failure`，見[捕捉例外的規則](../../error-handling/SKILL.md#捕捉例外的規則)。

業務規則、外部服務呼叫與通知放 Handler。

## 相關規則的位置

| 主題 | 唯一說明處 |
|------|-----------|
| `IDbContextFactory` | [ef-core SKILL](../../ef-core/SKILL.md#1-dbcontextfactory-模式) |
| N+1、`AsNoTracking`、批次 | [查詢最佳化](../../ef-core/references/query-optimization.md) |
| 日誌 | [日誌規則](../../middleware/references/middleware-architecture.md#日誌規則) |
| 測試 | [測試替身規則](../../bdd-testing/SKILL.md#測試替身規則) |

## 方法要表達意圖

```csharp
// ❌ 通用查詢，查詢邏輯散到呼叫端
Task<IEnumerable<Order>> FindWhere(Expression<Func<Order, bool>> predicate);
IQueryable<Order> GetAll();

// ✅ 明確的意圖
Task<IReadOnlyList<Order>> GetPendingOrdersByCustomerAsync(Guid customerId, CancellationToken cancel);
```

## 不建泛型 Repository

`GenericRepository<T>` 只是把 `DbContext.Set<T>()` 再包一層：`DbContext` 本身已是 Repository 與 Unit of Work。建立以資料表或業務操作命名的 Repository 即可。

## 從資料表導向改為需求導向

出現下列情況時重構：同一段邏輯在多個 Handler 重複、多個 Repository 的寫入必須一起成敗、出現 N+1。

1. 找出相關資料表與業務操作邊界。
2. 建立需求導向 Repository，把多步驟寫入移進同一個方法。
3. 呼叫端逐一改用新方法，以整合測試驗證。
4. 移除不再使用的舊方法。
