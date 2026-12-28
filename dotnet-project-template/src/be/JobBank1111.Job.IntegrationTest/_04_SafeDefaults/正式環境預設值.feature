@production @safe-defaults @member
Feature: 正式環境安全預設值與基礎設施契約
    驗證 Production 環境不會暴露測試端點、不啟用敏感偵錯開關、
    錯誤回應不洩漏例外型別與堆疊、401 含 TraceId、externalApi 帶出 TraceId、
    以及 SYS_SEQ_URL 未設定時不連線 Seq。

    Scenario Outline: 正式環境呼叫不到測試端點
        Given 初始化已登入的正式環境伺服器
        When 調用端發送 "GET" 請求至 "<Url>"
        Then 預期得到 HttpStatusCode 為 "404"

        Examples:
            | Url               |
            | api/v1/tests      |
            | api/v1/tests:throw |

    Scenario: 正式環境不啟用敏感偵錯開關（日誌不含 SQL 參數值）
        Given 初始化已登入且附帶記憶體日誌的正式環境伺服器
        Given 調用端已準備 Body 參數(Json)
        """
        { "email": "prod-sql-secret@example.com", "name": "正式環境機密姓名", "age": 30 }
        """
        When 調用端發送 "POST" 請求至 "api/v2/members"
        Then 預期得到 HttpStatusCode 為 "204"
        Then 正式環境記憶體日誌應包含 EF Core SQL 指令日誌與 Serilog 請求日誌
        Then 正式環境記憶體日誌不應包含 "prod-sql-secret@example.com"
        Then 正式環境記憶體日誌不應包含 "正式環境機密姓名"

    Scenario: 正式環境未處理例外回應不含例外型別、訊息與堆疊
        Given 初始化已登入且會拋出未處理例外的正式環境伺服器
        Given 調用端已準備 Body 參數(Json)
        """
        { "email": "prod-err@example.com", "name": "正式環境錯誤", "age": 30 }
        """
        When 調用端發送 "POST" 請求至 "api/v2/members"
        Then 預期得到 HttpStatusCode 為 "500"
        Then 預期回傳內容中路徑 "$.code" 的"字串等於" "Unknown"
        Then 正式環境錯誤回應應保留非空 TraceId
        Then 預期回應內容不包含 "NotSupportedException"
        Then 預期回應內容不包含 "InvalidOperationException"
        Then 預期回應內容不包含 "ExceptionType"
        Then 預期回應內容不包含 "敏感內部例外訊息"
        Then 預期回應內容不包含 "StackTrace"
        Then 預期回應內容不包含 "   at "

    Scenario: 401 回應含 TraceId
        Given 初始化未登入的測試伺服器
        Given 調用端已準備 Header 參數
            | x-trace-id     |
            | trace-401-test |
        When 調用端發送 "GET" 請求至 "api/v2/members:offset"
        Then 預期得到 HttpStatusCode 為 "401"
        Then 回應標頭 "x-trace-id" 應等於 "trace-401-test"
        Then 預期回傳內容中路徑 "$.traceId" 的"字串等於" "trace-401-test"

    Scenario: Development 環境維持假登入行為
        Given 初始化開發環境伺服器
        When 調用端發送 "GET" 請求至 "api/v2/members:offset"
        Then 預期得到 HttpStatusCode 為 "200"

    Scenario Outline: 正式環境未登入時健康檢查端點可用
        Given 初始化未登入的測試伺服器
        When 調用端發送 "GET" 請求至 "<Url>"
        Then 預期得到 HttpStatusCode 為 "200"

        Examples:
            | Url           |
            | health/live   |
            | health/ready  |

    Scenario: externalApi 用戶端能建立並依請求帶出 TraceId 且重用不混用
        Given 初始化測試伺服器
            | Now                       | UserId |
            | 2000-01-01T00:00:00+00:00 | yao    |
        When 以同一 externalApi 用戶端依序以 TraceId "ext-trace-001" 與 "ext-trace-002" 發送請求
        Then externalApi 實際送出的兩次請求應分別帶出 x-trace-id "ext-trace-001" 與 "ext-trace-002"

    Scenario: SYS_SEQ_URL 未設定時不連線 Seq
        Given SYS_SEQ_URL 未設定並啟動正式環境伺服器
        Then 正式環境不應註冊 Seq 日誌接收器

    Scenario: SYS_SEQ_URL 有設定時應註冊 Seq 日誌接收器
        Given SYS_SEQ_URL 設定為 "http://seq.test.invalid:5341" 並啟動正式環境伺服器
        Then 正式環境應註冊 Seq 日誌接收器

    Scenario: 正式環境請求含 Query String 時記憶體日誌不含查詢參數與 Request starting
        Given 初始化已登入且附帶記憶體日誌的正式環境伺服器
        Given 調用端已準備 Query 參數
            | email                      | token     |
            | prod-qs-secret@example.com | secret123 |
        When 調用端發送 "GET" 請求至 "health/live"
        Then 預期得到 HttpStatusCode 為 "200"
        Then 正式環境記憶體日誌應包含 Serilog 請求日誌
        Then 正式環境記憶體日誌不應包含 "prod-qs-secret@example.com"
        Then 正式環境記憶體日誌不應包含 "secret123"
        Then 正式環境記憶體日誌不應包含 "Request starting"

    Scenario: 401 回應含 TraceId 且有一筆 Serilog 存取紀錄
        Given 初始化未登入且附帶記憶體日誌的正式環境伺服器
        Given 調用端已準備 Header 參數
            | x-trace-id    |
            | trace-401-log |
        When 調用端發送 "GET" 請求至 "api/v2/members:offset"
        Then 預期得到 HttpStatusCode 為 "401"
        Then 回應標頭 "x-trace-id" 應等於 "trace-401-log"
        Then 預期回傳內容中路徑 "$.traceId" 的"字串等於" "trace-401-log"
        Then 正式環境記憶體日誌應包含 TraceId 為 "trace-401-log" 且狀態碼為 401 的 Serilog 請求日誌

    Scenario: 正式環境未處理例外的日誌與回應都帶呼叫端傳入的 x-trace-id
        Given 初始化已登入且會拋出未處理例外並附帶記憶體日誌的正式環境伺服器
        Given 調用端已準備 Header 參數
            | x-trace-id        |
            | trace-err-caller1 |
        Given 調用端已準備 Body 參數(Json)
        """
        { "email": "prod-err-trace@example.com", "name": "正式環境錯誤追蹤", "age": 30 }
        """
        When 調用端發送 "POST" 請求至 "api/v2/members"
        Then 預期得到 HttpStatusCode 為 "500"
        Then 回應標頭 "x-trace-id" 應等於 "trace-err-caller1"
        Then 預期回傳內容中路徑 "$.traceId" 的"字串等於" "trace-err-caller1"
        Then 正式環境記憶體日誌中 Error 等級記錄應包含 "trace-err-caller1"

    Scenario: 合法的 x-trace-id 會原樣帶回回應標頭與內容
        Given 初始化未登入的測試伺服器
        Given 調用端已準備 Header 參數
            | x-trace-id          |
            | valid_Trace.01:abc- |
        When 調用端發送 "GET" 請求至 "api/v2/members:offset"
        Then 預期得到 HttpStatusCode 為 "401"
        Then 回應標頭 "x-trace-id" 應等於 "valid_Trace.01:abc-"
        Then 預期回傳內容中路徑 "$.traceId" 的"字串等於" "valid_Trace.01:abc-"

    Scenario Outline: 不合法的 x-trace-id 應被捨棄並改用系統 TraceId 且不回 500
        Given 初始化未登入的測試伺服器
        Given 已準備不合法的 x-trace-id "<Kind>"
        When 調用端發送 "GET" 請求至 "api/v2/members:offset"
        Then 預期得到 HttpStatusCode 為 "401"
        Then 回應標頭 "x-trace-id" 不應包含不合法的 x-trace-id "<Kind>"
        Then 預期回傳內容中路徑 "$.traceId" 的"字串等於" 回應標頭 "x-trace-id"

        Examples:
            | Kind   |
            | 過長    |
            | 非ASCII |
