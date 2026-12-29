using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Serilog.Core;
using Xunit;

namespace JobBank1111.Job.WebAPI.IntegrationTest._04_SafeDefaults;

/// <summary>
/// 同一行程的多個主機各用自己的 logger：其他主機啟動或關閉，不影響本主機的請求日誌。
/// </summary>
public class HostLoggerIsolationTest
{
    [Fact]
    public async Task 其他主機啟動與關閉後_請求日誌仍寫到本主機()
    {
        TestAssistant.SetDummyEnvironmentVariablesIfMissing();
        var sink = new InMemoryLogSink();
        await using var factory = CreateFactory(sink);
        using var client = factory.CreateClient();

        var otherSink = new InMemoryLogSink();
        await using (var other = CreateFactory(otherSink))
        {
            using var otherClient = other.CreateClient();
            await client.GetAsync("/health/live");

            (await sink.WaitForRequestLogAsync()).Count(InMemoryLogSink.IsRequestLog).Should().Be(1);
            otherSink.Events.Any(InMemoryLogSink.IsRequestLog).Should().BeFalse();
        }

        sink.Clear();
        await client.GetAsync("/health/live");

        (await sink.WaitForRequestLogAsync()).Count(InMemoryLogSink.IsRequestLog).Should().Be(1);
    }

    private static WebApplicationFactory<Program> CreateFactory(InMemoryLogSink sink) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Production");
            builder.ConfigureTestServices(services => services.AddSingleton<ILogEventSink>(sink));
        });
}
