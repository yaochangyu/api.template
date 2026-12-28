using Microsoft.Data.SqlClient;

namespace JobBank1111.Testing.Common;

public class SqlServerGenerateScript
{
    public static string ClearAllRecord()
    {
        return @"
EXEC sp_MSForEachTable @command1='ALTER TABLE ? NOCHECK CONSTRAINT ALL', @whereand='AND o.name <> ''__EFMigrationsHistory'''
EXEC sp_MSForEachTable @command1='SET QUOTED_IDENTIFIER ON; TRUNCATE TABLE ?', @whereand='AND o.name <> ''__EFMigrationsHistory'''
EXEC sp_MSForEachTable @command1='ALTER TABLE ? WITH CHECK CHECK CONSTRAINT ALL', @whereand='AND o.name <> ''__EFMigrationsHistory'''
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