---
name: handler
description: Handler 業務邏輯層實作技能，協助開發者實作符合專案規範的 Handler，包含業務邏輯處理、流程協調、Result Pattern 錯誤處理與跨 Repository 操作。
---

### ⚠️ 前置條件
本 SKILL 須搭配閱讀：[開發規則](../../development-rules.md)

# Handler Skill

## 描述
Handler 業務邏輯層實作技能，協助開發者實作符合專案規範的 Handler，包含業務邏輯處理、流程協調、Result Pattern 錯誤處理等。

## 職責
- 實作核心業務邏輯
- 整合 Repository 進行資料操作
- 使用 Result Pattern 處理錯誤
- 支援 CancellationToken
- 協調跨 Repository 的流程

## 注意事項

### Handler 與 API 開發流程無關

Handler 是純業務邏輯層，不受「API First vs Code First」選擇影響：
- **API First**：Controller 實作自動產生的介面 → 呼叫 Handler
- **Code First**：Controller 直接實作 → 呼叫 Handler
- **結果**：Handler 代碼完全相同

因此本 SKILL 未區分 API 開發流程，所有 Handler 實作指導均適用於兩種方式。

👉 **API 開發流程選擇** → 參考 [`/api-development` SKILL](../api-development/SKILL.md)

## 能力

### 1. 業務邏輯實作
- 實作業務規則與驗證
- 流程協調與編排
- 跨 Repository 的流程協調（不開交易）

### 2. Result Pattern 整合
- 使用 `Result<TSuccess, TFailure>` 作為回傳類型
- 錯誤封裝與 Failure 物件建立
- 不拋出業務邏輯例外

### 3. 依賴注入
- 使用主建構函式注入
- 注入 Repository（不注入 DbContext 或 DbContextFactory）
- 注入 `IContextGetter<TraceContext>`（如需要）

### 4. 非同步程式設計
- 所有 I/O 操作使用 async/await
- 傳遞 CancellationToken
- 避免 .Result 或 .Wait()

## 使用方式

### 在 GitHub Copilot 中使用
```
@workspace 我需要實作 Handler 業務邏輯
```

### 直接呼叫 Skill
```
使用 handler 實作業務邏輯
```

## Handler 架構

```mermaid
graph LR
    A[Controller] --> B[Handler]
    B --> C[Repository 1]
    B --> D[Repository 2]
    B --> E[External Service]
    C --> F[(Database)]
    D --> F
```

## Handler 職責範圍

### ✅ Handler 應該做的事

1. **業務邏輯**
   - 業務規則驗證
   - 資料轉換與映射
   - 流程協調

2. **錯誤處理**
   - 使用 Result Pattern
   - 回傳業務失敗、轉發 Repository 的錯誤

### ❌ Handler 不應該做的事

1. **HTTP 相關邏輯**
   - 不處理 HTTP 請求/回應
   - 不設定 HTTP 狀態碼
   - 不處理路由

2. **直接資料存取**
   - 不直接操作 DbContext
   - 不撰寫 SQL 查詢
   - 透過 Repository 存取資料

3. **拋出業務例外**
   - 不使用 throw 拋出業務錯誤
   - 使用 Result Pattern 回傳錯誤

4. **捕捉例外、開交易、記錄日誌**
   - 見[捕捉例外的規則](../error-handling/SKILL.md#捕捉例外的規則)
   - 見[交易管理](../ef-core/SKILL.md#4-交易管理)
   - 見[日誌規則](../middleware/references/middleware-architecture.md#日誌規則)

## 實作範本

完整實作範本請參考生產代碼（透過 FileResolver）：
```bash
node .claude/skills/shared/FileResolver.js get-content \
  dotnet-project-template/src/be/JobBank1111.Job.WebAPI/Member/MemberHandler.cs
```

範本的會員程式有部分寫法尚未符合指南，衝突時以指南與[審查標準](../../../CODING_STANDARDS.md)為準。

## 核心模式

```csharp
public async Task<Result<int, Failure>> InsertAsync(InsertMemberRequest request,
    CancellationToken cancel = default)
{
    var queryResult = await repository.QueryEmailAsync(request.Email, cancel);
    if (queryResult.IsFailure)
    {
        return Result.Failure<int, Failure>(queryResult.Error);
    }

    if (queryResult.Value != null)
    {
        return Result.Failure<int, Failure>(new Failure
        {
            Code = nameof(FailureCode.DuplicateEmail),
            Message = "Email 重複",
            TraceId = traceContextGetter.Get()?.TraceId
        });
    }

    return await repository.InsertAsync(request, cancel);
}
```

先查再寫擋不住併發請求，唯一性要靠資料庫唯一索引，見[捕捉例外的規則](../error-handling/SKILL.md#捕捉例外的規則)的範例。

## 參考文件
- [Handler 最佳實踐](./references/handler-best-practices.md)

## 範本檔案
- 取得 Handler 實作：`node .claude/skills/shared/FileResolver.js get-content dotnet-project-template/src/be/JobBank1111.Job.WebAPI/Member/MemberHandler.cs`

## 注意事項

### 🔒 核心原則
1. **Result Pattern 必用**：不拋出業務邏輯例外
2. **不捕捉主操作的例外**（附帶工作除外）：見[捕捉例外的規則](../error-handling/SKILL.md#捕捉例外的規則)
3. **CancellationToken**：所有非同步方法都支援
4. **單一職責**：一個 Handler 對應一個功能領域

### 📋 最佳實踐
1. **不記錄日誌**（附帶工作失敗除外）：見[日誌規則](../middleware/references/middleware-architecture.md#日誌規則)
2. **業務驗證優先**：在資料庫操作前先驗證業務規則
3. **不開交易**：需要一起成敗的寫入交給同一個 Repository 方法
4. **避免過度設計**：從簡單開始，需要時再重構

### ✅ 成功指標
- [ ] 使用 Result Pattern 回傳
- [ ] 沒有交易；try/catch 與日誌只用於附帶工作
- [ ] 支援 CancellationToken
- [ ] 不包含 HTTP 相關邏輯
- [ ] 透過 Repository 存取資料

## 錯誤處理

### 常見錯誤 1：忘記傳遞 CancellationToken
```csharp
// ❌ 錯誤
await repository.InsertAsync(request);

// ✅ 正確
await repository.InsertAsync(request, cancel);
```

### 常見錯誤 2：拋出業務例外
```csharp
// ❌ 錯誤
if (queryResult.Value != null)
    throw new BusinessException("Email 已存在");

// ✅ 正確
if (queryResult.Value != null)
    return Result.Failure<int, Failure>(new Failure
    {
        Code = nameof(FailureCode.DuplicateEmail),
        Message = "Email 重複",
        TraceId = traceContextGetter.Get()?.TraceId
    });
```

## 相關 Skills
- `repository-design` - Repository 設計與實作
- `error-handling` - Result Pattern 與錯誤處理
- `api-development` - Controller 整合

## 相關 Agents
- `feature-development-agent` - 使用本 skill 的完整功能開發流程
