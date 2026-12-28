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

    Scenario: 相依服務可用端點在資料庫與 Redis 正常時回傳 200
        When 調用端發送 "GET" 請求至 "health/ready"
        Then 預期得到 HttpStatusCode 為 "200"
        Then 預期回傳內容中路徑 "$.status" 的"字串等於" "Healthy"
        Then 預期回傳內容中路徑 "$.checks.sqlserver.status" 的"字串等於" "Healthy"
        Then 預期回傳內容中路徑 "$.checks.redis.status" 的"字串等於" "Healthy"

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
        Then 預期回傳內容中路徑 "$.checks.sqlserver.status" 的"字串等於" "Unhealthy"
        Then 預期回傳內容中路徑 "$.checks.redis.status" 的"字串等於" "Healthy"
        Then 預期回應內容不包含 "pass@w0rd"

    Scenario: Redis 不可用時程式活著仍回傳 200
        Given 測試伺服器健康檢查連不上 Redis
        When 調用端發送 "GET" 請求至 "health/live"
        Then 預期得到 HttpStatusCode 為 "200"
        Then 預期回傳內容中路徑 "$.status" 的"字串等於" "Healthy"

    Scenario: Redis 不可用時相依服務可用回傳 503
        Given 測試伺服器健康檢查連不上 Redis
        When 調用端發送 "GET" 請求至 "health/ready"
        Then 預期得到 HttpStatusCode 為 "503"
        Then 預期回傳內容中路徑 "$.status" 的"字串等於" "Unhealthy"
        Then 預期回傳內容中路徑 "$.checks.redis.status" 的"字串等於" "Unhealthy"
        Then 預期回傳內容中路徑 "$.checks.sqlserver.status" 的"字串等於" "Healthy"
