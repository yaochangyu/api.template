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
            Environment.SetEnvironmentVariable(
                "SYS_DATABASE_CONNECTION_STRING",
                "Server=localhost,1433;Database=Member;User Id=SA;Password=pass@w0rd1~;TrustServerCertificate=True");

            var factory = (IDesignTimeDbContextFactory<MemberDbContext>)Activator.CreateInstance(factoryType!)!;
            using var dbContext = factory.CreateDbContext([]);

            Assert.NotNull(dbContext);
            Assert.True(dbContext.Database.IsSqlServer());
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
            File.WriteAllText(
                Path.Combine(envDir, "local.env"),
                "SYS_DATABASE_CONNECTION_STRING=Server=localhost,1433;Database=MemberFromFile;User Id=SA;Password=pass@w0rd1~;TrustServerCertificate=True\n");

            var subDir = Path.Combine(tempDir, "src", "be");
            Directory.CreateDirectory(subDir);
            Directory.SetCurrentDirectory(subDir);
            Environment.SetEnvironmentVariable("SYS_DATABASE_CONNECTION_STRING", null);

            var factory = new MemberDbContextFactory();
            using var dbContext = factory.CreateDbContext([]);

            Assert.NotNull(dbContext);
            Assert.True(dbContext.Database.IsSqlServer());
            Assert.Contains("Initial Catalog=MemberFromFile", dbContext.Database.GetConnectionString());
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
