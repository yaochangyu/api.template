# 中介軟體架構與設計

## 管線順序

以 [Program.cs](../../../../dotnet-project-template/src/be/JobBank1111.Job.WebAPI/Program.cs) 為準：

```csharp
app.UseHttpsRedirection();
app.UseRouting();
app.UseMiddleware<TraceContextMiddleware>();          // ① 追蹤與假登入
app.UseMiddleware<MeasurementMiddleware>();           // ② 計時
app.UseSerilogRequestLogging(...);                    // ③ 統一存取紀錄（含 401/404/500）
app.UseMiddleware<ExceptionHandlingMiddleware>();     // ④ 全域例外處理
app.UseMiddleware<UnauthorizedCheckMiddleware>();     // ⑤ 401 檢查（預設拒絕）
app.UseMiddleware<RequestParameterLoggerMiddleware>();// ⑥ 請求參數日誌
app.UseAuthorization();
```

④ 只接得到它之後拋出的例外；①、②、③ 拋出的例外不經過它，因此 `TraceContextMiddleware` 不得拋出例外或提前回 401。

## 各中介軟體職責

| 中介軟體 | 做什麼 |
|----------|--------|
| [TraceContextMiddleware](../../../../dotnet-project-template/src/be/JobBank1111.Job.WebAPI/TraceContextMiddleware.cs) | 取 `x-trace-id` 標頭（限 1～128 個 `[A-Za-z0-9._:-]`，沒有或不合法就改用 `HttpContext.TraceIdentifier`）、僅在 `Development` 模擬登入（`Signin`；上線前唯一需要替換為真實登入驗證的位置即此處）、設定 `TraceContext`、開 log scope、回寫回應標頭 |
| [MeasurementMiddleware](../../../../dotnet-project-template/src/be/JobBank1111.Job.WebAPI/MeasurementMiddleware.cs) | 記錄每個請求的耗時 |
| [ExceptionHandlingMiddleware](../../../../dotnet-project-template/src/be/JobBank1111.Job.WebAPI/ExceptionHandlingMiddleware.cs) | 捕捉未處理的例外、記錄一次、回 500（`Code = Unknown`）；非 Development 不回傳例外原文；用戶端取消請求（`RequestAborted` 已取消）回 499 且不記 Error；若 `Response.HasStarted` 為 `true` 則不再改寫狀態碼與回應本文 |
| [UnauthorizedCheckMiddleware](../../../../dotnet-project-template/src/be/JobBank1111.Job.WebAPI/UnauthorizedCheckMiddleware.cs) | 在 `UseSerilogRequestLogging` 與 `ExceptionHandlingMiddleware` 之後檢查驗證狀態；未標記 `IAllowAnonymous` 且未驗證時（含未知路徑）一律回傳 401 與含 `TraceId` 的標準 `Failure` |
| [RequestParameterLoggerMiddleware](../../../../dotnet-project-template/src/be/JobBank1111.Job.WebAPI/RequestParameterLoggerMiddleware.cs) | 回應為 2xx 或 4xx 時記錄請求參數（僅白名單標頭與路由資訊，不記請求本文）；記錄失敗只寫警告，不影響回應 |

請求資訊的擷取與白名單標頭清單在 [RequestInfoExtractor.cs](../../../../dotnet-project-template/src/be/JobBank1111.Job.WebAPI/RequestInfoExtractor.cs)。

## 日誌規則

本節是日誌的唯一說明處。

- Controller、Handler、Repository 不寫日誌（降級處理與附帶工作失敗除外，見下）。請求由中介軟體記錄，未捕捉的例外由 `ExceptionHandlingMiddleware` 記錄一次。
- 背景工作沒有全域處理，可自行記錄。
- 預期的失敗（`Result`）不寫錯誤日誌。帶 `Failure.Exception` 的失敗，由共用的回應轉換（`ActionResult`）記錄一次 Warning：錯誤碼、例外型別、TraceId，不記完整訊息。
- 降級處理（攔下預期例外後改走備援，沒有回傳失敗）與附帶工作失敗可在該處記錄一次，內容同上。
- 用戶端中斷請求（`RequestAborted` 已取消）不記 Error。
- 唯一鍵錯誤訊息可能含重複的值（如 Email），記錄例外物件前要留意；預期的資料庫例外（如唯一索引衝突）必須在 Repository 攔截並轉為 `Failure`，欄位長度限制必須在輸入驗證層先擋，避免未預期 `SqlException`（如截斷錯誤 2628）將敏感值寫入 Error 日誌。
- 日誌不含密碼、token、cookie、連線字串與個資（姓名、Email、電話等），包含請求本文、標頭、SQL 參數值與查詢標籤。
- `EnableSensitiveDataLogging()` 只在開發環境啟用。
- 用訊息範本加參數（`"... {TraceId}"`），不用字串內插。

請求資訊預設不記本文與查詢字串，僅記錄白名單標頭；新增含敏感欄位的端點時要一併留意。

## 新增中介軟體時

- 只處理跨領域關注點（追蹤、日誌、例外），不放業務邏輯。
- 不重複記錄其他中介軟體已記錄的資訊。
- 依它需要的資訊決定位置：需要 `TraceContext` 就排在 ① 之後；要讓它的例外被全域處理接住就排在 ④ 之後。
