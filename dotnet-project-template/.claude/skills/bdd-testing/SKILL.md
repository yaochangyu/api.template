---
name: bdd-testing
description: 寫或改測試時用：Reqnroll 情境與步驟、Testcontainers 測試環境、假身分與假時間、測試替身規則、測試失敗排查。
---

# 測試

需要資料庫的行為放整合測試 `src/be/JobBank1111.Job.IntegrationTest`（Reqnroll + xUnit，走完整 HTTP 管線）。單元測試 `src/be/JobBank1111.Job.Test` 只涵蓋不碰資料庫的邏輯（計算、轉換、對照）。要寫哪些、寫多少，使用者沒指定就詢問。

## 測試替身規則

本節是測試替身的唯一說明處。

<!--#if (USE_REDIS)-->
- 資料庫與 Redis 用真實服務（Testcontainers 或 CI 提供的同款服務），不用 InMemory 或 SQLite 代替。
<!--#else-->
- 資料庫用真實服務（Testcontainers 或 CI 提供的同款服務），不用 InMemory 或 SQLite 代替。
<!--#endif-->
- 不 mock Repository 或 DbContext。
- 替身只用於外部服務（HTTP 服務用 MockServer 容器），以及時間、識別碼、登入身分這類不固定的輸入。
- 無法使用 Docker 時，需要資料庫的測試就無法執行，不改用 mock。
- 單元測試只涵蓋不碰資料庫的邏輯（計算、轉換、對照），不依賴外部環境；Handler、Repository 需要資料庫的測試放整合測試專案。
- 每個測試自行準備資料，測試前清空。

API 端點一律以情境測試；不直接實例化 Controller。

## 加一個端點測試

1. 在功能資料夾（如 `_02_Member`）寫 `Xxx.feature`。
2. 先用下面的通用步驟。
3. 不夠才在同資料夾寫 `[Binding]`、繼承 `Steps` 的步驟類別。步驟是全域的，先找 [會員Step.cs](../../../src/be/JobBank1111.Job.IntegrationTest/_02_Member/會員Step.cs) 有沒有現成的。

```gherkin
@member
Feature: 會員改名

    Background:
        Given 初始化測試伺服器
            | Now                       | UserId |
            | 2000-01-01T00:00:00+00:00 | yao    |

    Scenario: 改名成功
        Given 資料庫已存在 Member 資料
            | Id | Email    | Name | Age |
            | 1  | yao@9527 | yao1 | 18  |
        Given 調用端已準備 Body 參數(Json)
        """
        { "name": "renamed" }
        """
        When 調用端發送 "PUT" 請求至 "api/v2/members/1/name"
        Then 預期得到 HttpStatusCode 為 "204"
        Then 預期資料庫已存在 Member 資料為
            | Id | Name    |
            | 1  | renamed |

    Scenario: 查無會員
        Given 調用端已準備 Body 參數(Json)
        """
        { "name": "renamed" }
        """
        When 調用端發送 "PUT" 請求至 "api/v2/members/none/name"
        Then 預期得到 HttpStatusCode 為 "404"
        Then 預期回傳內容中路徑 "$.code" 的"字串等於" "MemberNotFound"
```

<!--#if (USE_REDIS)-->
`@member` 讓快取與資料表結構在情境前後還原，會員相關的功能都要加。
<!--#else-->
`@member` 讓資料表結構在情境前後還原（記憶體快取隨測試伺服器重建），會員相關的功能都要加。
<!--#endif-->

更多可執行的寫法見 [飯粒.feature](../../../src/be/JobBank1111.Job.IntegrationTest/_01_Demo/飯粒.feature) 與 [會員.feature](../../../src/be/JobBank1111.Job.IntegrationTest/_02_Member/會員.feature)。

## 通用步驟

定義在 [BaseStep.cs](../../../src/be/JobBank1111.Job.IntegrationTest/BaseStep.cs)：

| 步驟 | 參數 |
|------|------|
| `Given 初始化測試伺服器` | 表格 `Now`、`UserId`；要放在送出請求之前 |
| `Given 資料庫已存在 Member 資料` | 表格，欄名同實體屬性 |
| `Given 調用端已準備 Header 參數` | 表格，欄名是標頭；值 `{{next-page-token}}` 代入上次回應的令牌 |
| `Given 調用端已準備 Query 參數`、`Given 調用端已準備以下 Query 參數` | 表格 |
| `Given 調用端已準備 Body 參數(Json)` | 文件字串 |
| `Given 建立假端點，HttpMethod = "…"，URL = "…"，StatusCode = "…"，ResponseContent =` | 文件字串；外部服務替身 |
| `When 調用端發送 "METHOD" 請求至 "url"` | 回應本文非空時必須是 JSON 物件；斷言只看最近一次回應（204 之後沒有 JSON 可比） |
| `Then 預期得到 HttpStatusCode 為 "200"` | |
| `Then 預期回傳內容為` | 文件字串，整份 JSON 比對 |
| `Then 預期回傳內容中路徑 "$.x" 的"字串等於" "值"` | 另有 `數值等於`、`布林值等於`、`Json等於`、`時間等於`；路徑必須存在 |
| `Then 預期回傳內容沒有 nextPageToken` | 最後一頁用；值為 null 的欄位不會出現在回應 |
| `Then 預期得到 Header 為` | 表格，欄名是回應標頭（不可重複），只填一列；同名多值以 `,` 串接 |
| `Then 預期資料庫已存在 Member 資料為` | 表格，比對整張表的資料列 |

## 環境

<!--#if (USE_REDIS)-->
- `BeforeTestRun` 以 [TestContainerFactory.cs](../../../src/be/JobBank1111.Testing.Common/TestContainerFactory.cs) 起資料庫、Redis、MockServer 容器，把連線字串寫進環境變數，套用 Migration。
<!--#else-->
- `BeforeTestRun` 以 [TestContainerFactory.cs](../../../src/be/JobBank1111.Testing.Common/TestContainerFactory.cs) 起資料庫與 MockServer 容器，把連線字串寫進環境變數，套用 Migration。
<!--#endif-->
- 容器整輪共用，不要每個測試各建一個；因此停用平行測試。
- 每個情境前清空資料表。清空只允許本機連線（`OnlySupportLocal`），不要放寬，也不要讓測試連到共用資料庫。
- [TestServer.cs](../../../src/be/JobBank1111.Job.IntegrationTest/TestServer.cs) 是 `WebApplicationFactory`，環境為 `Testing`。

## 身分與時間

`Testing` 不是 `Development`，沒有假登入：`TestServer` 以 [TestAuthStartupFilter.cs](../../../src/be/JobBank1111.Job.IntegrationTest/TestAuthStartupFilter.cs) 注入身分，否則每個請求都回 401。自建測試主機時也要加。時間用 `FakeTimeProvider`（值來自 `Now`），`TraceContext` 用 [ServiceCollectionExtension.cs](../../../src/be/JobBank1111.Job.IntegrationTest/ServiceCollectionExtension.cs) 的 `AddFakeContextAccessor`。

## 執行

```bash
task test-unit
task test-integration
```

沒有 `task` 時 `dotnet test` 指向對應的 `.csproj`。只跑部分用 `--filter "FullyQualifiedName~會員"`。

失敗排查：

- 容器起不來：確認 Docker 在執行（`docker info`）。Docker 不在預設位置時設環境變數 `DOCKER_HOST`。
- 全部 401：身分沒注入（見上節）。
- 步驟找不到：步驟類別缺 `[Binding]`，或文字與定義不一致。

更多 Reqnroll 寫法見 [reqnroll-best-practices.md](../../../docs/development/reqnroll-best-practices.md)。
