using JobBank1111.Job.DB;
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
        }
        finally
        {
            Environment.SetEnvironmentVariable("SYS_DATABASE_CONNECTION_STRING", original);
        }
    }
}
