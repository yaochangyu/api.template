#if (!USE_POSTGRES)
using Microsoft.Data.SqlClient;

namespace JobBank1111.Testing.Common;

public class SqlServerGenerateScript
{
    public static string ClearAllRecord()
    {
        return @"
IF OBJECT_ID('tempdb..#TemporalTables') IS NOT NULL DROP TABLE #TemporalTables;
CREATE TABLE #TemporalTables (
    MainTable nvarchar(512) NOT NULL,
    HistoryTable nvarchar(512) NOT NULL
);
INSERT INTO #TemporalTables (MainTable, HistoryTable)
SELECT QUOTENAME(s.name) + N'.' + QUOTENAME(t.name),
       QUOTENAME(hs.name) + N'.' + QUOTENAME(h.name)
FROM sys.tables t
INNER JOIN sys.schemas s ON t.schema_id = s.schema_id
INNER JOIN sys.tables h ON t.history_table_id = h.object_id
INNER JOIN sys.schemas hs ON h.schema_id = hs.schema_id
WHERE t.temporal_type = 2 AND t.is_ms_shipped = 0;

BEGIN TRY
    DECLARE @sqlOff nvarchar(max) = N'';
    SELECT @sqlOff += N'ALTER TABLE ' + MainTable + N' SET (SYSTEM_VERSIONING = OFF);' + CHAR(10)
    FROM #TemporalTables;
    IF @sqlOff <> N'' EXEC sp_executesql @sqlOff;

    DECLARE @sqlClear nvarchar(max) = N'';
    SELECT @sqlClear += N'ALTER TABLE ' + QUOTENAME(s.name) + N'.' + QUOTENAME(t.name) + N' NOCHECK CONSTRAINT ALL;' + CHAR(10)
    FROM sys.tables t
    INNER JOIN sys.schemas s ON t.schema_id = s.schema_id
    WHERE t.is_ms_shipped = 0 AND t.name <> N'__EFMigrationsHistory';

    SELECT @sqlClear += N'DELETE FROM ' + QUOTENAME(s.name) + N'.' + QUOTENAME(t.name) + N';' + CHAR(10)
    FROM sys.tables t
    INNER JOIN sys.schemas s ON t.schema_id = s.schema_id
    WHERE t.is_ms_shipped = 0 AND t.name <> N'__EFMigrationsHistory';

    SELECT @sqlClear += N'DBCC CHECKIDENT (''' + REPLACE(QUOTENAME(s.name) + N'.' + QUOTENAME(t.name), N'''', N'''''') + N''', RESEED, 0) WITH NO_INFOMSGS;' + CHAR(10)
    FROM sys.tables t
    INNER JOIN sys.schemas s ON t.schema_id = s.schema_id
    INNER JOIN sys.identity_columns ic ON ic.object_id = t.object_id
    WHERE t.is_ms_shipped = 0 AND t.name <> N'__EFMigrationsHistory' AND ic.last_value IS NOT NULL;

    SELECT @sqlClear += N'ALTER TABLE ' + QUOTENAME(s.name) + N'.' + QUOTENAME(t.name) + N' WITH CHECK CHECK CONSTRAINT ALL;' + CHAR(10)
    FROM sys.tables t
    INNER JOIN sys.schemas s ON t.schema_id = s.schema_id
    WHERE t.is_ms_shipped = 0 AND t.name <> N'__EFMigrationsHistory';

    IF @sqlClear <> N'' EXEC sp_executesql @sqlClear;
END TRY
BEGIN CATCH
    -- 先把外鍵與時態設定還原再拋出原始錯誤。逐項包 TRY，還原失敗不可中斷其他項目或蓋掉原始錯誤
    DECLARE @sqlRestoreCatch nvarchar(max) = N'';

    -- 殘留孤兒資料時 WITH CHECK 會失敗，退回只重新啟用（該外鍵為不受信任）
    SELECT @sqlRestoreCatch += N'BEGIN TRY ALTER TABLE ' + QUOTENAME(s.name) + N'.' + QUOTENAME(t.name) + N' WITH CHECK CHECK CONSTRAINT ALL; END TRY '
        + N'BEGIN CATCH BEGIN TRY ALTER TABLE ' + QUOTENAME(s.name) + N'.' + QUOTENAME(t.name) + N' CHECK CONSTRAINT ALL; END TRY BEGIN CATCH END CATCH END CATCH;' + CHAR(10)
    FROM sys.tables t
    INNER JOIN sys.schemas s ON t.schema_id = s.schema_id
    WHERE t.is_ms_shipped = 0 AND t.name <> N'__EFMigrationsHistory';

    SELECT @sqlRestoreCatch += N'BEGIN TRY ALTER TABLE ' + MainTable + N' SET (SYSTEM_VERSIONING = ON (HISTORY_TABLE = ' + HistoryTable + N')); END TRY BEGIN CATCH END CATCH;' + CHAR(10)
    FROM #TemporalTables;

    BEGIN TRY
        IF @sqlRestoreCatch <> N'' EXEC sp_executesql @sqlRestoreCatch;
    END TRY
    BEGIN CATCH
    END CATCH;

    DROP TABLE #TemporalTables;
    THROW;
END CATCH;

DECLARE @sqlOn nvarchar(max) = N'';
SELECT @sqlOn += N'ALTER TABLE ' + MainTable + N' SET (SYSTEM_VERSIONING = ON (HISTORY_TABLE = ' + HistoryTable + N'));' + CHAR(10)
FROM #TemporalTables;
IF @sqlOn <> N'' EXEC sp_executesql @sqlOn;
DROP TABLE #TemporalTables;
";
    }

    public static void OnlySupportLocal(string connectionString)
    {
        var allowData = new List<string>()
        {
            "localhost", 
            "127.0.0.1", 
            "172.17.0.1" //localhost in docker
        };
        var builder = new SqlConnectionStringBuilder(connectionString);
        var dataSource = builder.DataSource.Split(',')[0]; // Extract the IP part
        var contains = allowData.Contains(dataSource);
        if (contains == false)
        {
            throw new NotSupportedException($"伺服器只支援 localhost，目前連線字串為 {connectionString}");
        }
    }
}
#endif