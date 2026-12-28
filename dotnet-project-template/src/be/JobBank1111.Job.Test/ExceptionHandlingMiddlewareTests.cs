using System.Text.Json;
using JobBank1111.Job.WebAPI;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;

namespace JobBank1111.Job.Test;

public class ExceptionHandlingMiddlewareTests
{
    [Fact]
    public async Task InvokeAsync_WhenResponseHasStartedAndExceptionThrown_DoesNotThrow()
    {
        var context = CreateHttpContextWithStartedResponse();
        var middleware = CreateMiddleware(_ => throw new InvalidOperationException("downstream failure"));

        var exception = await Record.ExceptionAsync(() => middleware.InvokeAsync(context));

        Assert.Null(exception);
    }

    [Fact]
    public async Task InvokeAsync_WhenResponseHasStartedAndRequestAborted_DoesNotThrow()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var context = CreateHttpContextWithStartedResponse();
        context.RequestAborted = cts.Token;

        var middleware = CreateMiddleware(_ => throw new OperationCanceledException(cts.Token));

        var exception = await Record.ExceptionAsync(() => middleware.InvokeAsync(context));

        Assert.Null(exception);
    }

    private static ExceptionHandlingMiddleware CreateMiddleware(RequestDelegate next)
    {
        return new ExceptionHandlingMiddleware(
            next,
            NullLogger<ExceptionHandlingMiddleware>.Instance,
            new JsonSerializerOptions(),
            new StubHostEnvironment());
    }

    private static DefaultHttpContext CreateHttpContextWithStartedResponse()
    {
        var context = new DefaultHttpContext
        {
            RequestServices = new ServiceCollection().BuildServiceProvider()
        };
        context.Features.Set<IHttpResponseFeature>(new StartedResponseFeature());
        return context;
    }

    private sealed class StartedResponseFeature : IHttpResponseFeature
    {
        private int _statusCode = StatusCodes.Status200OK;

        public int StatusCode
        {
            get => _statusCode;
            set
            {
                if (HasStarted)
                {
                    throw new InvalidOperationException(
                        "StatusCode cannot be set because the response has already started.");
                }

                _statusCode = value;
            }
        }

        public string? ReasonPhrase { get; set; }
        public IHeaderDictionary Headers { get; set; } = new HeaderDictionary();
        public Stream Body { get; set; } = Stream.Null;
        public bool HasStarted => true;

        public void OnStarting(Func<object, Task> callback, object state) { }
        public void OnCompleted(Func<object, Task> callback, object state) { }
    }

    private sealed class StubHostEnvironment : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Production;
        public string ApplicationName { get; set; } = "Test";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
