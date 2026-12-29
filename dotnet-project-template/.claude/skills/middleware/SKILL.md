---
name: middleware
description: 改請求管線、新增中介軟體、寫日誌、使用 TraceContext 或接上登入驗證時用。
---

# 中介軟體、日誌與 TraceContext

## 管線順序

以 [Program.cs](../../../src/be/JobBank1111.Job.WebAPI/Program.cs) 為準：`UseHttpsRedirection` → `UseRouting` → ① → ② → ③ → ④ → ⑤ → ⑥ → `UseAuthorization`。

| 順序 | 中介軟體 | 做什麼 |
|------|----------|--------|
| ① | [TraceContextMiddleware.cs](../../../src/be/JobBank1111.Job.WebAPI/TraceContextMiddleware.cs) | 取 `x-trace-id`（1～128 個 `[A-Za-z0-9._:-]`，否則用 `HttpContext.TraceIdentifier`）並回寫回應標頭；僅 `Development` 假登入（`Signin`）；設定 `TraceContext` 與 log scope |
| ② | [MeasurementMiddleware.cs](../../../src/be/JobBank1111.Job.WebAPI/MeasurementMiddleware.cs) | 記錄耗時 |
| ③ | `UseSerilogRequestLogging` | 存取紀錄（含 401、404、500） |
| ④ | [ExceptionHandlingMiddleware.cs](../../../src/be/JobBank1111.Job.WebAPI/ExceptionHandlingMiddleware.cs) | 未捕捉例外記錄一次、回 500（`Unknown`）；用戶端取消回 499 且不記 Error；回應已開始則不改寫 |
| ⑤ | [UnauthorizedCheckMiddleware.cs](../../../src/be/JobBank1111.Job.WebAPI/UnauthorizedCheckMiddleware.cs) | 預設拒絕：端點沒標 `AllowAnonymous` 且未驗證（含未知路徑）回 401 |
| ⑥ | [RequestParameterLoggerMiddleware.cs](../../../src/be/JobBank1111.Job.WebAPI/RequestParameterLoggerMiddleware.cs) | 回應 2xx 或 4xx 時記請求參數；記錄失敗只寫警告 |

④ 只接得到它之後的例外，所以 ①～③ 不得拋例外或提前回 401。

## 接上登入驗證

沒有內建登入驗證。上線前把 `TraceContextMiddleware` 的 `Signin` 換成真實機制（JWT Bearer、Cookie 等）；①要在 ⑤ 之前把 `HttpContext.User` 設好，因為 ⑤ 排在 `UseAuthorization` 之前。

## 日誌規則

本節是日誌的做法說明；條文是 [CODING_STANDARDS.md](../../../CODING_STANDARDS.md) 的 L1～L6。

- Controller、Handler、Repository 不寫日誌。請求由中介軟體記錄，未捕捉例外由 ④ 記一次。例外：降級處理（攔下預期例外改走備援）與附帶工作失敗記一次；沒有全域處理的背景工作可自行記錄。
- 預期的失敗（`Result`）不寫錯誤日誌；帶 `Failure.Exception` 的失敗已由 `ActionResult` 記一次 Warning。
- 不記密碼、token、cookie、連線字串與個資。請求資訊由 [RequestInfoExtractor.cs](../../../src/be/JobBank1111.Job.WebAPI/RequestInfoExtractor.cs) 擷取：白名單標頭與路由值，不記本文與查詢字串。路由會被記錄，所以不把個資放在路由。
- 沒攔下的資料庫例外會整個寫進 Error 日誌。預期的衝突要在 Repository 攔下，欄位長度要在輸入驗證先擋。
<!--#if (USE_POSTGRES)-->
- 資料庫例外的訊息與屬性可能帶有資料值，記錄例外物件前要留意。
<!--#else-->
- 唯一鍵錯誤訊息含重複的值（如 Email），截斷錯誤 2628 含被截斷的值，記錄例外物件前要留意。
<!--#endif-->
- 用訊息範本加參數（`"... {TraceId}"`），不用字串內插。`EnableSensitiveDataLogging()` 只在 Development 啟用（已在 `AddDatabase` 設好）。

## TraceContext

[TraceContext.cs](../../../src/be/JobBank1111.Job.WebAPI/TraceContext.cs) 是不可變 record，只有 `TraceId` 與 `UserId`。

- 讀：注入 [IContextGetter.cs](../../../src/be/JobBank1111.Infrastructure/TraceContext/IContextGetter.cs) 的 `IContextGetter<TraceContext>`，在方法內 `Get()`，可能是 `null`。
- 寫：只有中介軟體用 `IContextSetter<TraceContext>`。
- 實作是 [ContextAccessor.cs](../../../src/be/JobBank1111.Infrastructure/TraceContext/ContextAccessor.cs)（`AsyncLocal`），由 `AddContextAccessor` 註冊為 singleton。

測試要指定身分時的做法見 [bdd-testing](../bdd-testing/SKILL.md#身分與時間)。

## 新增中介軟體

只放跨領域關注點，不放業務邏輯，不重複記錄別人記過的資訊。需要 `TraceContext` 就排在 ① 之後；要讓它的例外被全域處理接住就排在 ④ 之後。下游呼叫用 `HttpContext.RequestAborted`。
