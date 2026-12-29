using JobBank1111.Job.DB;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace JobBank1111.Job.Test;

public class MemberDbContextFactoryTests
{
    [Fact]
    public void DesignTimeDbContextFactory_ExistsAndCreatesMemberDbContext()
    {
        var factoryType = typeof(MemberDbContext).Assembly
            .GetTypes()
            .FirstOrDefault(t =>
                !t.IsAbstract &&
                !t.IsInterface &&
                typeof(IDesignTimeDbContextFactory<MemberDbContext>).IsAssignableFrom(t));

        Assert.NotNull(factoryType);

        var original = Environment.GetEnvironmentVariable("SYS_DATABASE_CONNECTION_STRING");
        try
        {
#if USE_POSTGRES
            Environment.SetEnvironmentVariable(
                "SYS_DATABASE_CONNECTION_STRING",
                "Host=localhost;Port=5432;Database=jobbank1111_db;Username=postgres;Password=postgres");

            var factory = (IDesignTimeDbContextFactory<MemberDbContext>)Activator.CreateInstance(factoryType!)!;
            using var dbContext = factory.CreateDbContext([]);

            Assert.NotNull(dbContext);
            Assert.True(dbContext.Database.IsNpgsql());
#else
            Environment.SetEnvironmentVariable(
                "SYS_DATABASE_CONNECTION_STRING",
                "Server=localhost,1433;Database=jobbank1111_db;User Id=SA;Password=pass@w0rd1~;TrustServerCertificate=True");

            var factory = (IDesignTimeDbContextFactory<MemberDbContext>)Activator.CreateInstance(factoryType!)!;
            using var dbContext = factory.CreateDbContext([]);

            Assert.NotNull(dbContext);
            Assert.True(dbContext.Database.IsSqlServer());
#endif
        }
        finally
        {
            Environment.SetEnvironmentVariable("SYS_DATABASE_CONNECTION_STRING", original);
        }
    }

    [Fact]
    public void CreateDbContext_WhenEnvVarMissing_ReadsFromLocalEnvFile()
    {
        var originalEnvVar = Environment.GetEnvironmentVariable("SYS_DATABASE_CONNECTION_STRING");
        var originalCwd = Directory.GetCurrentDirectory();
        var tempDir = Path.Combine(Path.GetTempPath(), $"factory-test-{Guid.NewGuid():N}");

        try
        {
            var envDir = Path.Combine(tempDir, "env");
            Directory.CreateDirectory(envDir);
#if USE_POSTGRES
            File.WriteAllText(
                Path.Combine(envDir, "local.env"),
                "SYS_DATABASE_CONNECTION_STRING=Host=localhost;Port=5432;Database=member_from_file;Username=postgres;Password=postgres\n");
#else
            File.WriteAllText(
                Path.Combine(envDir, "local.env"),
                "SYS_DATABASE_CONNECTION_STRING=Server=localhost,1433;Database=MemberFromFile;User Id=SA;Password=pass@w0rd1~;TrustServerCertificate=True\n");
#endif

            var subDir = Path.Combine(tempDir, "src", "be");
            Directory.CreateDirectory(subDir);
            Directory.SetCurrentDirectory(subDir);
            Environment.SetEnvironmentVariable("SYS_DATABASE_CONNECTION_STRING", null);

            var factory = new MemberDbContextFactory();
            using var dbContext = factory.CreateDbContext([]);

            Assert.NotNull(dbContext);
#if USE_POSTGRES
            Assert.True(dbContext.Database.IsNpgsql());
            Assert.Contains("Database=member_from_file", dbContext.Database.GetConnectionString());
#else
            Assert.True(dbContext.Database.IsSqlServer());
            Assert.Contains("Initial Catalog=MemberFromFile", dbContext.Database.GetConnectionString());
#endif
        }
        finally
        {
            Directory.SetCurrentDirectory(originalCwd);
            Environment.SetEnvironmentVariable("SYS_DATABASE_CONNECTION_STRING", originalEnvVar);
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public void CreateDbContext_WhenKeyIsRepeatedInLocalEnv_UsesLastValue()
    {
        var originalEnvVar = Environment.GetEnvironmentVariable("SYS_DATABASE_CONNECTION_STRING");
        var originalCwd = Directory.GetCurrentDirectory();
        var tempDir = Path.Combine(Path.GetTempPath(), $"factory-repeat-{Guid.NewGuid():N}");

        try
        {
            Directory.CreateDirectory(Path.Combine(tempDir, "env"));
#if USE_POSTGRES
            const string format = "SYS_DATABASE_CONNECTION_STRING=Host=localhost;Database={0};Username=postgres;Password=postgres";
#else
            const string format = "SYS_DATABASE_CONNECTION_STRING=Server=localhost;Database={0};User Id=SA;Password=pass@w0rd1~";
#endif
            File.WriteAllLines(
                Path.Combine(tempDir, "env", "local.env"),
                [string.Format(format, "first_value"), string.Format(format, "last_value")]);
            Directory.SetCurrentDirectory(tempDir);
            Environment.SetEnvironmentVariable("SYS_DATABASE_CONNECTION_STRING", null);

            using var dbContext = new MemberDbContextFactory().CreateDbContext([]);

            Assert.Contains("last_value", dbContext.Database.GetConnectionString());
        }
        finally
        {
            Directory.SetCurrentDirectory(originalCwd);
            Environment.SetEnvironmentVariable("SYS_DATABASE_CONNECTION_STRING", originalEnvVar);
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public void CreateDbContext_WhenConnectionStringMissingEverywhere_ThrowsWithoutSecret()
    {
        var originalEnvVar = Environment.GetEnvironmentVariable("SYS_DATABASE_CONNECTION_STRING");
        var originalCwd = Directory.GetCurrentDirectory();
        var tempDir = Path.Combine(Path.GetTempPath(), $"factory-missing-{Guid.NewGuid():N}");

        try
        {
            Directory.CreateDirectory(tempDir);
            Directory.SetCurrentDirectory(tempDir);
            Environment.SetEnvironmentVariable("SYS_DATABASE_CONNECTION_STRING", null);

            var factory = new MemberDbContextFactory();
            var ex = Assert.Throws<InvalidOperationException>(() => factory.CreateDbContext([]));

            Assert.Contains("SYS_DATABASE_CONNECTION_STRING", ex.Message);
            Assert.DoesNotContain("Password=", ex.Message);
        }
        finally
        {
            Directory.SetCurrentDirectory(originalCwd);
            Environment.SetEnvironmentVariable("SYS_DATABASE_CONNECTION_STRING", originalEnvVar);
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }
}
