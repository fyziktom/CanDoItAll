using System.Text;
using System.Text.Json;
using CanDoItAll.Modules.Workspace.ApiAccess;
using CanDoItAll.Web.Api;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace CanDoItAll.Tests.Integration.Api;

public sealed class ApiTransportMiddlewareTests {
    [Theory]
    [InlineData("StartAgentScopedExecutionRun")]
    [InlineData("RespondToAgentExecutionApprovals")]
    public async Task Unexpected_error_links_sanitized_server_diagnostics_to_client_without_replaying(string endpoint) {
        const string marker = "private-probe";
        const string trace = "server-trace";
        using var services = new ServiceCollection().AddLogging().AddOptions().BuildServiceProvider();
        using var body = new MemoryStream();
        var context = new DefaultHttpContext { TraceIdentifier = trace, RequestServices = services };
        context.Request.Scheme = Uri.UriSchemeHttps;
        context.Request.Path = "/api/agents/" + marker;
        context.Request.Headers.Authorization = "Bearer " + marker;
        context.SetEndpoint(new Endpoint(null, new EndpointMetadataCollection(new EndpointNameMetadata(endpoint)), marker));
        context.Response.Body = body;
        var logger = new Capture();
        var calls = 0;
        var middleware = new ApiTransportMiddleware(_ => {
            calls++;
            throw new InvalidOperationException(marker, new IOException(marker));
        }, logger);

        await middleware.InvokeAsync(context, Options.Create(new ApiAccessOptions()));

        Assert.Equal(1, calls);
        Assert.Equal(StatusCodes.Status500InternalServerError, context.Response.StatusCode);
        var response = Encoding.UTF8.GetString(body.ToArray());
        using var json = JsonDocument.Parse(response);
        Assert.Equal(trace, json.RootElement.GetProperty("correlationId").GetString());
        Assert.Equal("api.internal-error", json.RootElement.GetProperty("errors")[0].GetProperty("code").GetString());
        Assert.DoesNotContain(marker, response, StringComparison.Ordinal);
        Assert.DoesNotContain(nameof(IOException), response, StringComparison.Ordinal);
        Assert.DoesNotContain(endpoint, response, StringComparison.Ordinal);
        var line = Assert.Single(logger.Messages);
        Assert.Contains(trace, line, StringComparison.Ordinal);
        Assert.Contains(endpoint, line, StringComparison.Ordinal);
        Assert.Contains(nameof(InvalidOperationException), line, StringComparison.Ordinal);
        Assert.Contains(nameof(IOException), line, StringComparison.Ordinal);
        Assert.Contains(nameof(ApiTransportMiddlewareTests), line, StringComparison.Ordinal);
        Assert.DoesNotContain(marker, line, StringComparison.Ordinal);
    }

    private sealed class Capture : ILogger<ApiTransportMiddleware> {
        public List<string> Messages { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => logLevel == LogLevel.Error;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter) {
            Assert.Null(exception);
            Messages.Add(formatter(state, exception));
        }
    }
}
