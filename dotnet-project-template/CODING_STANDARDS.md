# 程式審查標準

適用於 .NET Web API（Controller → Handler → Repository、EF Core）。

用法：審查者看 diff 與判定所需的相關檔案（L、V 類與 M4 另看變更說明），逐條判定「符合／不符合／不適用」；仍缺資訊時標「無法判定」並寫出缺什麼。回報時引用編號。寫法與範例在各節的「細節」連結，本頁不重複。

- 標「（範本決定）」的條目是取捨，不是通用原則；專案可以列入例外清單。
- 例外清單以編號引用；編號不重用、不改義。
- 排除 T1（直接注入 DbContext）時要一併決定 T3：各 Repository 共用同一個 DbContext，Handler 開交易技術上有效，須自行指定交易由誰負責。T2「使用同一個 DbContext」仍適用。

## 分層（A）

- **A1** Controller 只做取參數、格式驗證（必填、長度、格式）、呼叫 Handler、轉回應，不含業務判斷，也不使用 DbContext 或 Repository。理由：業務規則只有一個位置。
- **A2** Handler 不使用 HTTP 型別（`HttpContext`、`IActionResult`、狀態碼），也不使用 DbContext（範本決定）。理由：業務邏輯不綁定傳輸與儲存方式。
- **A3** Repository 不做輸入驗證或業務規則判斷，交易內必須一起判斷的條件除外。理由：規則散在兩層會各改各的。
- **A4** 工具自動產生的檔案不手動修改。理由：重新產生時會被覆蓋。

細節：[分層與 Controller](./.claude/skills/api-development/SKILL.md#controller)、[Handler](./.claude/skills/handler/SKILL.md)

## 錯誤處理（E）

- **E1** 預期的業務失敗以回傳值表示，不 `throw`（範本決定）。理由：呼叫端從簽章就知道要處理。
- **E2** 只 `catch` 指名的預期例外型別（可加 `when`）；不寫 `catch (Exception)` 或沒有型別的 `catch`。`catch (Exception ex) when (ex is T1 or T2)` 視同符合，條件是 `when` 成立時例外必為列出的型別；只看旗標或訊息、`is not`、用 `||` 接其他條件者不符合。除外：全域例外處理；沒有全域處理的進入點（背景工作、程式啟動），須記錄；清理後以 `throw;` 原樣重拋；附帶工作，須記錄。附帶工作指失敗也不改變主操作結果或回應的工作，例如寄信成功後的斷線、記錄請求參數；`try` 只包附帶工作，不得包住主操作。理由：攔下未知例外會讓它失去統一記錄。
- **E3** 把例外轉成錯誤物件時保留原始例外。理由：否則查不到根因。
- **E4** 不在 `catch` 裡記錄後又重拋。理由：同一個錯誤只記錄一次。
- **E5** 開發環境以外回給用戶端的錯誤，不含例外訊息、堆疊、SQL、請求原始內容、資料庫實體或其他人的資料。理由：避免洩漏內部細節與他人個資。
- **E6** 錯誤回應帶追蹤識別碼（標頭或本文皆可）。理由：用來對回伺服器日誌。
- **E7** 新增的錯誤碼同時定義 HTTP 狀態碼對應。理由：漏掉會落到預設值（通常是 500）。

細節：[錯誤處理](./.claude/skills/error-handling/SKILL.md#捕捉例外的規則)

## 資料存取與交易（T）

- **T1** 以 `IDbContextFactory` 建立 DbContext 並用 `await using` 釋放，不直接注入 DbContext（範本決定）。理由：生命週期由使用它的方法控制。
- **T2** 要一起成功或失敗的多表寫入，放在同一個 Repository 方法、使用同一個 DbContext；提交超過一次時以交易包住。理由：另一個 DbContext 的寫入不受該交易保護。
- **T3** Controller 與 Handler 不開交易。理由：在 T1 之下，它們不持有實際寫入用的連線。
- **T4** 交易範圍內不呼叫外部服務。理由：無法回滾，且拉長鎖定時間。
- **T5** 先查再寫的唯一性檢查，必須另有資料庫唯一索引，並處理唯一鍵衝突。理由：併發請求會同時通過查詢。

細節：[DbContextFactory](./.claude/skills/ef-core/SKILL.md#dbcontextfactory)、[交易](./.claude/skills/ef-core/SKILL.md#交易)

## 查詢（Q）

- **Q1** 回傳實體的唯讀查詢加 `AsNoTracking()`（投影成非實體型別，或 DbContext 已設定預設不追蹤時不需要）。理由：省去變更追蹤。
- **Q2** 迴圈內不逐筆查詢；分批處理大量資料除外。理由：N+1。
- **Q3** 筆數隨資料成長的清單查詢要分頁，且每頁筆數有伺服器端上限；匯出與背景批次改用分批或串流。由單一使用者或單一主檔自然有界的小清單，若寫入時由業務規則或資料庫約束保證上限且不超過 100 筆（例如一人最多綁 5 個裝置），可不分頁，並在註解寫明上限在哪裡保證；只在查詢加 `Take` 不算保證，只是目前筆數少者仍須分頁。理由：避免一次載入整張表。
- **Q4** 分頁查詢的 `OrderBy` 欄位組合必須唯一（最後加主鍵）；游標分頁依同一組欄位排序與篩選。理由：否則頁與頁會重複或遺漏。
- **Q5** SQL 使用參數，不拼接字串；`FromSql`／`FromSqlInterpolated` 的內插會轉成參數，不算拼接。資料表與欄位名無法參數化，用白名單。理由：SQL Injection。
- **Q6** 只在特定資料庫成立的語法或提示，在註解標明適用的資料庫；專案已固定使用單一資料庫時不適用。理由：換資料庫時會失效。

細節：[查詢最佳化](./.claude/skills/ef-core/references/query-optimization.md)

## 非同步（S）

- **S1** 有非同步版本的 I/O 一律用非同步版本（`Add`／`AddRange` 不是 I/O，不需改用 `AddAsync`）。理由：同步呼叫佔住執行緒。
- **S2** 不用 `Task` 的 `.Result`、`.Wait()`、`GetAwaiter().GetResult()`；已 `await Task.WhenAll` 之後取值除外。理由：可能死結或耗盡執行緒。
- **S3** 非同步方法接收 `CancellationToken`，並傳給每個支援它的下游呼叫。簽章由框架固定者（中介軟體用 `HttpContext.RequestAborted`、測試步驟）除外；必須做完的補償或清理可用 `CancellationToken.None`。理由：請求取消後停止耗用資源。
- **S4** 每個 `Task` 都要 `await`、回傳給呼叫端，或交給 `Task.WhenAll` 後 await；不可丟著不管。理由：否則例外遺失、完成時間不可知。

細節：[非同步](./.claude/skills/handler/SKILL.md#非同步)

## Repository 劃分（R）

- **R1** 不新增泛型 Repository（`Repository<T>`）（範本決定）。理由：只是再包一層 DbContext。
- **R2** Repository 的公開方法不回傳 `IQueryable`，也不接收任意查詢條件（`Expression`）。理由：查詢邏輯會散到呼叫端。
- **R3** 跨主表的多表寫入，方法放在以業務操作命名的 Repository，不拆到各資料表的 Repository；只隨主表存在的明細表由主表的 Repository 處理。理由：同 T2。

細節：[Repository 劃分](./.claude/skills/repository-design/SKILL.md#決策檢查清單)

## Migration（M）

- **M1** 已合併到主分支的 Migration 不修改，另建新的。理由：各環境的結構會分岔。
- **M2** `Down()` 能還原 `Up()`；無法還原時在註解說明。理由：部署失敗要能退回。
- **M3** 不對既有資料表直接新增既沒有預設值也不可為 null 的欄位；空表除外。理由：既有資料列會讓 Migration 失敗。
- **M4** 欄位改名、改型別、刪除，分成「先加新、搬資料、後移除舊」多次部署；停機部署或尚未上線時不適用，需在變更說明註明。理由：新舊版程式會同時存在。
- **M5** 應用程式啟動時不自動對正式環境套用 Migration。理由：結構變更需要先審查與備份。

細節：[Migration 策略](./.claude/skills/ef-core/references/migration-strategy.md)

## 日誌與敏感資料（L）

- **L1** Controller、Handler、Repository 不寫日誌（範本決定）；請求與未捕捉例外由中介軟體記錄，沒有全域處理的背景工作可自行記錄，降級處理與附帶工作失敗時可在該處記錄一次。理由：避免重複與漏遮罩。
- **L2** 日誌（含請求本文、標頭、SQL 參數與查詢標籤）不含密碼、token、cookie、連線字串與個資（姓名、Email、電話等）。理由：日誌的讀者比資料庫多。
- **L3** 日誌用訊息範本加參數，不用字串內插。理由：才能結構化查詢。
- **L4** `EnableSensitiveDataLogging()` 這類開關只在開發環境啟用。理由：會把參數值寫進日誌。
- **L5** 機密不寫進版控內的程式或設定檔；只能連到本機開發環境或測試容器的預設密碼除外。理由：進了歷史就收不回。
- **L6** 用戶端中斷請求（`RequestAborted` 已取消）不記 Error。理由：不是系統錯誤。

細節：[日誌規則](./.claude/skills/middleware/SKILL.md#日誌規則)

## 測試（V）

- **V1** 需要資料庫的測試用真實資料庫（Testcontainers 或 CI 提供的同款服務），不用 InMemory 或 SQLite 代替。理由：行為不同。
- **V2** 不 mock Repository 或 DbContext；替身只用於外部服務，以及時間、識別碼、登入身分這類不固定的輸入。理由：mock 驗不到查詢與交易。
- **V3** 新增或變更端點行為時附上走完整 HTTP 管線的整合測試；決定不寫時在變更說明註明。理由：審查者才分得出是遺漏還是決定。
- **V4** 不直接實例化 Controller 做測試。理由：繞過路由、驗證與中介軟體。
- **V5** 每個測試自行準備資料，不依賴執行順序。理由：單獨重跑要得到相同結果。

細節：[測試替身規則](./.claude/skills/bdd-testing/SKILL.md#測試替身規則)
