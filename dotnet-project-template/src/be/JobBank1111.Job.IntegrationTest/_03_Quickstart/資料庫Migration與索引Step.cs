using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Reqnroll;

namespace JobBank1111.Job.WebAPI.IntegrationTest._03_Quickstart;

[Binding]
public class 資料庫Migration與索引Step : Steps
{
    private const string AppliedMigrationsKey = "AppliedMigrations";

    [When(@"查詢資料庫的 Migration 紀錄")]
    public async Task When查詢資料庫的Migration紀錄()
    {
        await using var dbContext = await this.ScenarioContext.GetMemberDbContextFactory().CreateDbContextAsync();
        var applied = (await dbContext.Database.GetAppliedMigrationsAsync()).ToList();
        this.ScenarioContext.Set(applied, AppliedMigrationsKey);
    }

    [Then(@"資料庫至少已套用 (\d+) 個 Migration")]
    public void Then資料庫至少已套用個Migration(int minCount)
    {
        var applied = this.ScenarioContext.Get<List<string>>(AppliedMigrationsKey);
        applied.Count.Should().BeGreaterThanOrEqualTo(minCount, "資料庫應由 EF Core Migration 建立");
    }

    [Then(@"MemberDbContext 模型與 Migration 沒有未產生的差異")]
    public async Task ThenMemberDbContext模型與Migration沒有未產生的差異()
    {
        await using var dbContext = await this.ScenarioContext.GetMemberDbContextFactory().CreateDbContextAsync();
        dbContext.Database.GetMigrations().Should().NotBeEmpty("應至少有一個 EF Core Migration");
        dbContext.Database.HasPendingModelChanges().Should().BeFalse("模型與 Migration 之間不應有未產生的差異");
    }

    [Then(@"資料表 ""(.*)"" 應有名為 ""(.*)"" 的唯一索引涵蓋欄位 ""(.*)""")]
    public async Task Then資料表應有名為的唯一索引涵蓋欄位(string tableName, string indexName, string columnName)
    {
        await using var dbContext = await this.ScenarioContext.GetMemberDbContextFactory().CreateDbContextAsync();
#if USE_POSTGRES
        var count = await dbContext.Database.SqlQueryRaw<int>(
            """
            SELECT COUNT(*)::int AS "Value"
            FROM pg_class t
            JOIN pg_namespace n ON n.oid = t.relnamespace
            JOIN pg_index ix ON ix.indrelid = t.oid
            JOIN pg_class i ON i.oid = ix.indexrelid
            JOIN pg_attribute a ON a.attrelid = t.oid AND a.attnum = ANY(ix.indkey)
            WHERE n.nspname = 'public'
              AND t.relname = {0}
              AND i.relname = {1}
              AND ix.indisunique = true
              AND ix.indisvalid = true
              AND ix.indnkeyatts = 1
              AND a.attname = {2}
            """,
            tableName, indexName, columnName).SingleAsync();
#else
        var count = await dbContext.Database.SqlQueryRaw<int>(
            """
            SELECT COUNT(*) AS [Value]
            FROM sys.indexes i
            WHERE i.object_id = OBJECT_ID({0})
              AND i.name = {1}
              AND i.is_unique = 1
              AND i.is_disabled = 0
              AND (
                  SELECT COUNT(*)
                  FROM sys.index_columns ic
                  WHERE ic.object_id = i.object_id
                    AND ic.index_id = i.index_id
                    AND ic.is_included_column = 0
              ) = 1
              AND EXISTS (
                  SELECT 1
                  FROM sys.index_columns ic
                  INNER JOIN sys.columns c ON ic.object_id = c.object_id AND ic.column_id = c.column_id
                  WHERE ic.object_id = i.object_id
                    AND ic.index_id = i.index_id
                    AND ic.is_included_column = 0
                    AND c.name = {2}
              )
            """,
            tableName, indexName, columnName).SingleAsync();
#endif

        count.Should().Be(1, $"資料表 {tableName} 應有名為 {indexName} 的單欄唯一索引涵蓋 {columnName}");
    }

    [Then(@"資料表 ""(.*)"" 應有涵蓋欄位 ""(.*)"" 的唯一索引")]
    public async Task Then資料表應有涵蓋欄位的唯一索引(string tableName, string columnName)
    {
        await using var dbContext = await this.ScenarioContext.GetMemberDbContextFactory().CreateDbContextAsync();
#if USE_POSTGRES
        var count = await dbContext.Database.SqlQueryRaw<int>(
            """
            SELECT COUNT(*)::int AS "Value"
            FROM pg_class t
            JOIN pg_namespace n ON n.oid = t.relnamespace
            JOIN pg_index ix ON ix.indrelid = t.oid
            JOIN pg_attribute a ON a.attrelid = t.oid AND a.attnum = ANY(ix.indkey)
            WHERE n.nspname = 'public'
              AND t.relname = {0}
              AND ix.indisunique = true
              AND ix.indisvalid = true
              AND ix.indnkeyatts = 1
              AND a.attname = {1}
            """,
            tableName, columnName).SingleAsync();
#else
        var count = await dbContext.Database.SqlQueryRaw<int>(
            """
            SELECT COUNT(*) AS [Value]
            FROM sys.indexes i
            WHERE i.object_id = OBJECT_ID({0})
              AND i.is_unique = 1
              AND i.is_disabled = 0
              AND (
                  SELECT COUNT(*)
                  FROM sys.index_columns ic
                  WHERE ic.object_id = i.object_id
                    AND ic.index_id = i.index_id
                    AND ic.is_included_column = 0
              ) = 1
              AND EXISTS (
                  SELECT 1
                  FROM sys.index_columns ic
                  INNER JOIN sys.columns c ON ic.object_id = c.object_id AND ic.column_id = c.column_id
                  WHERE ic.object_id = i.object_id
                    AND ic.index_id = i.index_id
                    AND ic.is_included_column = 0
                    AND c.name = {1}
              )
            """,
            tableName, columnName).SingleAsync();
#endif

        count.Should().BeGreaterThanOrEqualTo(1, $"資料表 {tableName} 應有涵蓋 {columnName} 的單欄唯一索引");
    }

    [Given(@"資料庫存在參照 Member 的外鍵子表與資料")]
    public async Task Given資料庫存在參照Member的外鍵子表與資料()
    {
        await using var dbContext = await this.ScenarioContext.GetMemberDbContextFactory().CreateDbContextAsync();
#if USE_POSTGRES
        await dbContext.Database.ExecuteSqlRawAsync("""
            CREATE TABLE IF NOT EXISTS "MemberChild" (
                "Id" varchar(50) PRIMARY KEY,
                "MemberId" varchar(50) NOT NULL REFERENCES "Member"("Id")
            );
            """);
        await dbContext.Database.ExecuteSqlRawAsync("""
            INSERT INTO "Member" ("Id", "Email", "Name", "Age", "CreatedAt", "ChangedAt")
            VALUES ('fk-parent-1', 'fk@example.com', 'fk', 20, NOW(), NOW());
            INSERT INTO "MemberChild" ("Id", "MemberId")
            VALUES ('fk-child-1', 'fk-parent-1');
            """);
#else
        await dbContext.Database.ExecuteSqlRawAsync("""
            IF OBJECT_ID('dbo.MemberChild', 'U') IS NULL
            CREATE TABLE dbo.MemberChild (
                Id varchar(50) NOT NULL PRIMARY KEY,
                MemberId varchar(50) NOT NULL CONSTRAINT FK_MemberChild_Member FOREIGN KEY REFERENCES dbo.Member(Id)
            );
            """);
        await dbContext.Database.ExecuteSqlRawAsync("""
            INSERT INTO dbo.Member (Id, Email, Name, Age, CreatedAt, ChangedAt)
            VALUES ('fk-parent-1', 'fk@example.com', 'fk', 20, SYSUTCDATETIME(), SYSUTCDATETIME());
            INSERT INTO dbo.MemberChild (Id, MemberId)
            VALUES ('fk-child-1', 'fk-parent-1');
            """);
#endif
    }

    [When(@"清除全部測試資料")]
    public async Task When清除全部測試資料()
    {
        await using var dbContext = await this.ScenarioContext.GetMemberDbContextFactory().CreateDbContextAsync();
        try
        {
            dbContext.ClearAllData();
        }
        catch (Exception ex)
        {
            this.ScenarioContext.Set(ex);
        }
    }

    [Then(@"Member 與外鍵子表皆應清空且不發生錯誤")]
    public async Task ThenMember與外鍵子表皆應清空且不發生錯誤()
    {
        await using var dbContext = await this.ScenarioContext.GetMemberDbContextFactory().CreateDbContextAsync();
        try
        {
            this.ScenarioContext.TryGetValue<Exception>(out var ex).Should().BeFalse(
                ex is null ? string.Empty : $"清除資料不應失敗：{ex.Message}");

            (await dbContext.Members.CountAsync()).Should().Be(0);
#if USE_POSTGRES
            var childCount = await dbContext.Database
                .SqlQueryRaw<int>("SELECT COUNT(*)::int AS \"Value\" FROM \"MemberChild\"")
                .SingleAsync();
            childCount.Should().Be(0);
#else
            var childCount = await dbContext.Database
                .SqlQueryRaw<int>("SELECT COUNT(*) AS [Value] FROM dbo.MemberChild")
                .SingleAsync();
            childCount.Should().Be(0);

            var untrustedFkCount = await dbContext.Database
                .SqlQueryRaw<int>("SELECT COUNT(*) AS [Value] FROM sys.foreign_keys WHERE is_not_trusted = 1")
                .SingleAsync();
            untrustedFkCount.Should().Be(0, "清除資料後外鍵約束必須維持受信任狀態 (WITH CHECK)");
#endif
        }
        finally
        {
#if USE_POSTGRES
            await dbContext.Database.ExecuteSqlRawAsync("""DROP TABLE IF EXISTS "MemberChild";""");
#else
            await dbContext.Database.ExecuteSqlRawAsync("""IF OBJECT_ID('dbo.MemberChild', 'U') IS NOT NULL DROP TABLE dbo.MemberChild;""");
#endif
        }
    }
}
