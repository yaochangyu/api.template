namespace JobBank1111.Testing.Common;

public class NpgsqlGenerateScript
{
    public static string ClearAllRecord()
    {
        return @"
DO $$
DECLARE tbl_list text;
BEGIN
    SELECT string_agg(format('%I.%I', schemaname, tablename), ', ')
    INTO tbl_list
    FROM pg_tables
    WHERE schemaname NOT IN ('pg_catalog', 'information_schema')
      AND tablename <> '__EFMigrationsHistory';

    IF tbl_list IS NOT NULL THEN
        EXECUTE 'TRUNCATE TABLE ' || tbl_list || ' RESTART IDENTITY CASCADE';
    END IF;
END;
$$;
";
    }

    public static string CreateChannelIdSeq()
    {
        return "Create SEQUENCE channel_channel_id_seq RESTART WITH 1;";
    }

    public static string ReseedChannelIdSeq()
    {
        return "ALTER SEQUENCE channel_channel_id_seq RESTART WITH 1;";
    }

    // public static void OnlySupportLocal(string connectionString)
    // {
    //     var builder = new NpgsqlConnectionStringBuilder(connectionString);
    //     if (string.Compare(builder.Host, "LOCALHOST", StringComparison.InvariantCultureIgnoreCase) != 0
    //         && string.Compare(builder.Host, "127.0.0.1", StringComparison.InvariantCultureIgnoreCase) != 0
    //         && string.Compare(builder.Host, "172.17.0.1", StringComparison.InvariantCultureIgnoreCase) !=
    //         0 // docker 建立容器時的預設位置
    //        )
    //     {
    //         throw new NotSupportedException($"伺服器只支援 localhost，目前連線字串為 {connectionString}");
    //     }
    // }
}