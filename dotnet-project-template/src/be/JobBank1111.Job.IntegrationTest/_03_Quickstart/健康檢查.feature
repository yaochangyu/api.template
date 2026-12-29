@health
Feature: 健康檢查
    區分「程式活著 (liveness)」與「相依服務可用 (readiness)」

    Background:
        Given 初始化測試伺服器
            | Now                       | UserId |
            | 2000-01-01T00:00:00+00:00 | yao    |

    Scenario: 程式活著端點在服務正常時回傳 200
        When 調用端發送 "GET" 請求至 "health/live"
        Then 預期得到 HttpStatusCode 為 "200"
        Then 預期回傳內容中路徑 "$.status" 的"字串等於" "Healthy"

    Scenario: 相依服務可用端點在服務正常時回傳 200
        When 調用端發送 "GET" 請求至 "health/ready"
        Then 預期得到 HttpStatusCode 為 "200"
        Then 預期回傳內容中路徑 "$.status" 的"字串等於" "Healthy"
        Then 預期資料庫健康檢查狀態為 "Healthy"
        Then 預期相依快取健康檢查狀態為 "Healthy"

    Scenario: 資料庫不可用時程式活著仍回傳 200
        Given 測試伺服器連不上資料庫
        When 調用端發送 "GET" 請求至 "health/live"
        Then 預期得到 HttpStatusCode 為 "200"
        Then 預期回傳內容中路徑 "$.status" 的"字串等於" "Healthy"

    Scenario: 資料庫不可用時相依服務可用回傳 503
        Given 測試伺服器連不上資料庫
        When 調用端發送 "GET" 請求至 "health/ready"
        Then 預期得到 HttpStatusCode 為 "503"
        Then 預期回傳內容中路徑 "$.status" 的"字串等於" "Unhealthy"
        Then 預期資料庫健康檢查狀態為 "Unhealthy"
        Then 預期相依快取健康檢查狀態為 "Healthy"
        Then 預期回應內容不包含 "SecretDbPass_9527"
        Then 預期回應內容不包含 "127.0.0.1"
        Then 預期回應內容不包含 "SecretDbName"
        Then 預期回應內容不包含 "Server="
        Then 預期回應內容不包含 "Host="
        Then 預期回應內容不包含 "Exception"

    Scenario: 資料庫位址不回應且未設定 Connect Timeout 時相依服務可用在 5 秒內回傳 503
        Given 測試伺服器連向不回應的資料庫位址
        When 於 "5" 秒內完成 GET 請求至 "health/ready"
        Then 預期得到 HttpStatusCode 為 "503"
        Then 預期回傳內容中路徑 "$.status" 的"字串等於" "Unhealthy"
        Then 預期資料庫健康檢查狀態為 "Unhealthy"
        Then 預期相依快取健康檢查狀態為 "Healthy"
        Then 預期回應內容不包含 "SecretDbPass_9527"
        Then 預期回應內容不包含 "127.0.0.1"
        Then 預期回應內容不包含 "SecretDbName"
        Then 預期回應內容不包含 "Exception"

    Scenario: 資料庫連線逾時後不殘留連線也沒有未觀察的例外
        Given 開始收集未觀察的資料庫例外
        Given 測試伺服器連向不回應的資料庫位址
        When 調用端發送 "GET" 請求至 "health/ready"
        When 調用端發送 "GET" 請求至 "health/ready"
        When 調用端發送 "GET" 請求至 "health/ready"
        Then 預期得到 HttpStatusCode 為 "503"
        Then 預期不回應的資料庫位址在 "2" 秒內沒有殘留連線
        Then 預期沒有未觀察的資料庫例外
