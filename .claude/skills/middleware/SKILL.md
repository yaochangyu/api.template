---
name: middleware
description: 中介軟體實作技能，協助開發者實作符合專案規範的中介軟體，包含 TraceContext 管理、Exception Handling、Request Logging 與管線配置。
---

### ⚠️ 前置條件
本 SKILL 須搭配閱讀：[開發規則](../../development-rules.md)

# Middleware Skill

## 描述
中介軟體實作技能，協助開發者實作符合專案規範的中介軟體，包含 TraceContext 管理、Exception Handling、Request Logging 等。

## 職責
- TraceContext 管理與注入
- Exception Handling 實作
- Request/Response Logging
- 中介軟體管線配置

## 注意事項

### Middleware 與 API 開發流程無關

中介軟體是應用層級的基礎設施，不受「API First vs Code First」選擇影響：
- **API First**：自動產生的 Controller 在已配置的中介軟體管線中執行
- **Code First**：手動實作的 Controller 在已配置的中介軟體管線中執行
- **結果**：中介軟體配置代碼完全相同

因此本 SKILL 未區分 API 開發流程，所有中介軟體實作指導均適用於兩種方式。

👉 **API 開發流程選擇** → 參考 [`/api-development` SKILL](../api-development/SKILL.md)

## 中介軟體

管線順序、各中介軟體職責與日誌規則見[中介軟體架構](./references/middleware-architecture.md)。

- `TraceContextMiddleware`：TraceId、身分、TraceContext
- `MeasurementMiddleware`：記錄請求耗時
- `ExceptionHandlingMiddleware`：未捕捉例外記錄一次並回 500（範本整體目前會記兩次，見架構頁）
- `RequestParameterLoggerMiddleware`：記錄請求參數

## 參考文件
- [中介軟體架構](./references/middleware-architecture.md)
- [TraceContext 管理](./references/tracecontext-management.md)

## 實作參考

取得中介軟體實作範例（透過 FileResolver）：
```bash
node .claude/skills/shared/FileResolver.js get-content \
  dotnet-project-template/src/be/JobBank1111.Job.WebAPI/TraceContextMiddleware.cs
```
