using JobBank1111.Infrastructure;
using JobBank1111.Job.WebAPI;

namespace JobBank1111.Job.Test;

public class ReviewRegressionTests
{
    private sealed record OptionalTestEnv : EnvironmentVariableBase<string>
    {
        public OptionalTestEnv(Func<string?, string> converter)
            : base(converter, isRequired: false)
        {
        }
    }

    [Fact]
    public void EnvironmentVariableBase_WhenOptionalAndUnset_PassesNullToConverter()
    {
        Environment.SetEnvironmentVariable(nameof(OptionalTestEnv), null);
        string? received = "not-called";

        var env = new OptionalTestEnv(raw =>
        {
            received = raw;
            return raw ?? "default";
        });

        Assert.Null(received);
        Assert.Equal("default", env.Value);
    }

    [Fact]
    public void Failure_DefaultMessage_IsNull()
    {
        var failure = new Failure();
        Assert.Null(failure.Message);
    }
}
