using FluentAssertions;
using Reqnroll;
using Xunit;

namespace JobBank1111.Job.WebAPI.IntegrationTest;

public class ScenarioContextExtensionTests
{
    private sealed class TrackingDisposable(Action? onDispose = null) : IDisposable
    {
        public bool Disposed { get; private set; }

        public void Dispose()
        {
            Disposed = true;
            onDispose?.Invoke();
        }
    }

    [Fact]
    public void DisposeTrackedResources_WhenOneThrows_DisposesRemainingAndThrowsAggregateException()
    {
        var first = new TrackingDisposable();
        var second = new TrackingDisposable(() => throw new InvalidOperationException("boom-second"));
        var third = new TrackingDisposable(() => throw new ArgumentException("boom-third"));
        var list = new List<IDisposable> { first, second, third };

        var act = () => ScenarioContextExtension.DisposeAll(list);

        var ex = act.Should().Throw<AggregateException>().Which;
        ex.InnerExceptions.Should().HaveCount(2);
        first.Disposed.Should().BeTrue("前一個資源即使後續資源拋出例外也必須被釋放");
        second.Disposed.Should().BeTrue();
        third.Disposed.Should().BeTrue();
        list.Should().BeEmpty();
    }
}
