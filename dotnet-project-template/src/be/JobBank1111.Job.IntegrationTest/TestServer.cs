using JobBank1111.Infrastructure.TraceContext;
using JobBank1111.Job.WebAPI.IntegrationTest._01_Demo;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Microsoft.VisualStudio.TestPlatform.TestHost;

namespace JobBank1111.Job.WebAPI.IntegrationTest;

public class TestServer(DateTimeOffset now, 
                        string userId)
    : WebApplicationFactory<Program>
{
    private void ConfigureServices(IServiceCollection services)
    {
        services.AddControllers()
            .AddApplicationPart(typeof(TestController).Assembly);
        
        //模擬身分
        services.AddFakeContextAccessor(userId);
        services.AddSingleton<IStartupFilter>(new TestAuthStartupFilter(userId));
        
        //模擬現在時間
        var fakeTimeProvider = new FakeTimeProvider(now);
        services.AddSingleton<TimeProvider>(fakeTimeProvider);
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.ConfigureServices(this.ConfigureServices);
    }
}