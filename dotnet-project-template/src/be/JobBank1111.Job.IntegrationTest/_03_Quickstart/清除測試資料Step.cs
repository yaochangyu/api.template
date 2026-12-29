using System.Data.Common;
using FluentAssertions;
using JobBank1111.Job.DB;
using Microsoft.EntityFrameworkCore;
using Reqnroll;

// 測試用的 DDL 只帶入本檔寫死的識別字；步驟方法須為實體方法供 Reqnroll 綁定
#pragma warning disable EF1002, CA1822

namespace JobBank1111.Job.WebAPI.IntegrationTest._03_Quickstart;

[Binding]
public class 清除測試資料Step : Steps
{
    private const string FailureMessage = "清除失敗模擬";

    private Exception? _failure;

    [Given(@"資料庫另有參照 Member 的子資料表")]
    public async Task Given資料庫另有參照Member的子資料表()
    {
        await using var dbContext = await CreateDbContextAsync();
        var now = DateTimeOffset.UnixEpoch;
        dbContext.Members.Add(new DB.Member
        {
            Id = "clear-1",
            Email = "clear@example.com",
            CreatedAt = now,
            CreatedBy = "test",
            ChangedAt = now,
            ChangedBy = "test"
        });
        await dbContext.SaveChangesAsync();

#if USE_POSTGRES
        await dbContext.Database.ExecuteSqlRawAsync("""
            CREATE TABLE "MemberClearChild" ("MemberId" varchar(50) NOT NULL REFERENCES "Member" ("Id"));
            INSERT INTO "MemberClearChild" VALUES ('clear-1');
            """);
#else
        await dbContext.Database.ExecuteSqlRawAsync("""
            CREATE TABLE MemberClearChild (MemberId varchar(50) NOT NULL REFERENCES Member (Id));
            INSERT INTO MemberClearChild VALUES ('clear-1');
            """);
        foreach (var table in new[] { "ClearAuditA", "ClearAuditB" })
        {
            await dbContext.Database.ExecuteSqlRawAsync($"""
                CREATE TABLE {table} (
                    Id int NOT NULL PRIMARY KEY,
                    ValidFrom datetime2 GENERATED ALWAYS AS ROW START NOT NULL,
                    ValidTo datetime2 GENERATED ALWAYS AS ROW END NOT NULL,
                    PERIOD FOR SYSTEM_TIME (ValidFrom, ValidTo)
                ) WITH (SYSTEM_VERSIONING = ON (HISTORY_TABLE = dbo.{table}History));
                """);
        }
#endif
    }

    [Given(@"清除 ""(.*)"" 資料表時會發生錯誤")]
    public async Task Given清除資料表時會發生錯誤(string table)
    {
        await using var dbContext = await CreateDbContextAsync();
#if USE_POSTGRES
        await dbContext.Database.ExecuteSqlRawAsync($"""
            CREATE FUNCTION clear_failure() RETURNS trigger LANGUAGE plpgsql
            AS $$ BEGIN RAISE EXCEPTION '{FailureMessage}'; END $$;
            CREATE TRIGGER clear_failure BEFORE TRUNCATE ON "{table}" EXECUTE FUNCTION clear_failure();
            """);
#else
        await dbContext.Database.ExecuteSqlRawAsync(
            $"CREATE TRIGGER ClearFailure ON {table} AFTER DELETE AS THROW 50001, N'{FailureMessage}', 1;");
#endif
    }

    [When(@"清除全部測試資料並記錄錯誤")]
    public async Task When清除全部測試資料並記錄錯誤()
    {
        await using var dbContext = await CreateDbContextAsync();
        try
        {
            dbContext.ClearAllData();
        }
        catch (DbException ex)
        {
            _failure = ex;
        }
    }

    [Then(@"預期保留原始的清除錯誤")]
    public void Then預期保留原始的清除錯誤()
    {
        _failure.Should().NotBeNull();
        _failure!.Message.Should().Contain(FailureMessage);
    }

    [Then(@"預期子資料表的父資料依清除結果留存")]
    public async Task Then預期子資料表的父資料依清除結果留存()
    {
#if USE_POSTGRES
        const int expectedParents = 1; // TRUNCATE 失敗即整批回復
        var parents = await CountAsync("SELECT count(*)::int AS \"Value\" FROM \"Member\"");
#else
        const int expectedParents = 0; // 父資料已刪除、子資料成為孤兒，走「只重新啟用」的路徑
        var parents = await CountAsync("SELECT COUNT(*) AS Value FROM Member");
#endif
        parents.Should().Be(expectedParents);
    }

    [Then(@"預期所有外鍵為啟用且受信任")]
    public async Task Then預期所有外鍵為啟用且受信任()
    {
#if USE_POSTGRES
        var broken = await CountAsync("SELECT count(*)::int AS \"Value\" FROM pg_constraint WHERE contype = 'f' AND NOT convalidated");
        // convalidated 看不出觸發程序被停用
        broken += await CountAsync("SELECT count(*)::int AS \"Value\" FROM pg_trigger WHERE tgisinternal AND tgenabled = 'D'");
#else
        var broken = await CountAsync("SELECT COUNT(*) AS Value FROM sys.foreign_keys WHERE is_disabled = 1 OR is_not_trusted = 1");
#endif
        broken.Should().Be(0);
        await AssertChildForeignKeyExistsAsync();
    }

    [Then(@"預期所有外鍵為啟用")]
    public async Task Then預期所有外鍵為啟用()
    {
#if USE_POSTGRES
        // PostgreSQL 的 TRUNCATE 是單一交易，失敗時資料與外鍵都不變
        var disabled = await CountAsync("SELECT count(*)::int AS \"Value\" FROM pg_trigger WHERE tgisinternal AND tgenabled = 'D'");
#else
        var disabled = await CountAsync("SELECT COUNT(*) AS Value FROM sys.foreign_keys WHERE is_disabled = 1");
#endif
        disabled.Should().Be(0);
        await AssertChildForeignKeyExistsAsync();
    }

    [Then(@"預期資料表的結構設定維持不變")]
    public async Task Then預期資料表的結構設定維持不變()
    {
#if USE_POSTGRES
#else
        var temporal = await CountAsync("SELECT COUNT(*) AS Value FROM sys.tables WHERE temporal_type = 2");
        temporal.Should().Be(2);
#endif
        await AssertChildForeignKeyExistsAsync();
    }

    // 只數壞掉的外鍵時，外鍵整個不見也會通過
    private async Task AssertChildForeignKeyExistsAsync()
    {
#if USE_POSTGRES
        var foreignKeys = await CountAsync("SELECT count(*)::int AS \"Value\" FROM pg_constraint WHERE contype = 'f' AND conrelid = to_regclass('public.\"MemberClearChild\"')");
#else
        var foreignKeys = await CountAsync("SELECT COUNT(*) AS Value FROM sys.foreign_keys WHERE parent_object_id = OBJECT_ID('MemberClearChild')");
#endif
        foreignKeys.Should().Be(1, "子資料表的外鍵應仍存在");
    }

    [AfterScenario("clear-failure")]
    public async Task DropClearFailureObjects()
    {
        await using var dbContext = await CreateDbContextAsync();
#if USE_POSTGRES
        await dbContext.Database.ExecuteSqlRawAsync("""
            DROP FUNCTION IF EXISTS clear_failure() CASCADE;
            DROP TABLE IF EXISTS "MemberClearChild";
            """);
#else
        await dbContext.Database.ExecuteSqlRawAsync("""
            DROP TRIGGER IF EXISTS ClearFailure;
            DROP TABLE IF EXISTS MemberClearChild;
            """);
        foreach (var table in new[] { "ClearAuditA", "ClearAuditB" })
        {
            await dbContext.Database.ExecuteSqlRawAsync($"""
                IF EXISTS (SELECT 1 FROM sys.tables WHERE name = '{table}' AND temporal_type = 2)
                    ALTER TABLE {table} SET (SYSTEM_VERSIONING = OFF);
                DROP TABLE IF EXISTS {table};
                DROP TABLE IF EXISTS {table}History;
                """);
        }
#endif
    }

    private async Task<int> CountAsync(string sql)
    {
        await using var dbContext = await CreateDbContextAsync();
        return await dbContext.Database.SqlQueryRaw<int>(sql).SingleAsync();
    }

    private Task<MemberDbContext> CreateDbContextAsync() =>
        this.ScenarioContext.GetMemberDbContextFactory().CreateDbContextAsync();
}
