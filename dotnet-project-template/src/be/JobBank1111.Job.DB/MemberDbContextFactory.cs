using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace JobBank1111.Job.DB;

/// <summary>
/// 提供 EF Core CLI（migrations add / database update）於設計階段建立 <see cref="MemberDbContext"/>。
/// </summary>
public class MemberDbContextFactory : IDesignTimeDbContextFactory<MemberDbContext>
{
    private const string ConnectionStringEnvKey = "SYS_DATABASE_CONNECTION_STRING";

    public MemberDbContext CreateDbContext(string[] args)
    {
        var connectionString = Environment.GetEnvironmentVariable(ConnectionStringEnvKey);
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            connectionString = ReadFromLocalEnv(ConnectionStringEnvKey);
        }

        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException(
                $"找不到環境變數 {ConnectionStringEnvKey}，請先設定環境變數或複製 env/local.env.example 為 env/local.env。");
        }

        var optionsBuilder = new DbContextOptionsBuilder<MemberDbContext>();
#if USE_POSTGRES
        optionsBuilder.UseNpgsql(connectionString);
#else
        optionsBuilder.UseSqlServer(connectionString);
#endif
        return new MemberDbContext(optionsBuilder.Options);
    }

    private static string? ReadFromLocalEnv(string targetKey)
    {
        var directory = new DirectoryInfo(Directory.GetCurrentDirectory());
        while (directory != null)
        {
            var localEnvPath = Path.Combine(directory.FullName, "env", "local.env");
            if (File.Exists(localEnvPath))
            {
                // 與 docker compose --env-file 一致：同一個鍵出現多次時取最後一個
                string? value = null;
                foreach (var rawLine in File.ReadAllLines(localEnvPath))
                {
                    var line = rawLine.Trim();
                    if (string.IsNullOrEmpty(line) || line.StartsWith('#'))
                    {
                        continue;
                    }

                    var separatorIndex = line.IndexOf('=');
                    if (separatorIndex <= 0)
                    {
                        continue;
                    }

                    var key = line[..separatorIndex].Trim();
                    if (string.Equals(key, targetKey, StringComparison.Ordinal))
                    {
                        value = line[(separatorIndex + 1)..];
                    }
                }

                return value;
            }

            directory = directory.Parent;
        }

        return null;
    }
}
