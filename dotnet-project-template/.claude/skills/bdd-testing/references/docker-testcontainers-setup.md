# Docker Testcontainers 設定指南

測試用什麼替身見[測試替身規則](../SKILL.md#測試替身規則)。

## 前置條件

Docker 已安裝且執行中。`TestContainerFactory` 會把 `DOCKER_HOST` 設為 `tcp://127.0.0.1:2375`，並停用 Ryuk。

## 範本的做法

| 檔案 | 負責 |
|------|------|
| [TestContainerFactory.cs](../../../../dotnet-project-template/src/be/JobBank1111.Testing.Common/TestContainerFactory.cs) | 建立 SQL Server、Redis、PostgreSQL、MockServer 容器 |
| [BaseStep.cs](../../../../dotnet-project-template/src/be/JobBank1111.Job.IntegrationTest/BaseStep.cs) | 整輪測試啟動一次容器、把連線字串寫進環境變數、每個情境前清資料、結束時停止容器 |
| [TestServer.cs](../../../../dotnet-project-template/src/be/JobBank1111.Job.IntegrationTest/TestServer.cs) | `WebApplicationFactory`：`Testing` 環境、假身分、假時間 |
| [DbContextExtensions.cs](../../../../dotnet-project-template/src/be/JobBank1111.Job.IntegrationTest/DbContextExtensions.cs) | 建立結構、執行種子 SQL、清資料（僅限本機連線） |

應用程式由環境變數取得容器連線，測試不需要覆寫 DI 裡的 DbContext 註冊。

套件版本以 [JobBank1111.Job.IntegrationTest.csproj](../../../../dotnet-project-template/src/be/JobBank1111.Job.IntegrationTest/JobBank1111.Job.IntegrationTest.csproj) 與 [JobBank1111.Testing.Common.csproj](../../../../dotnet-project-template/src/be/JobBank1111.Testing.Common/JobBank1111.Testing.Common.csproj) 為準。

## 注意事項

- 容器整輪共用，不要每個測試各建一個。
- 共用資料庫，所以停用平行測試（`DisableTestParallelization = true`）。
