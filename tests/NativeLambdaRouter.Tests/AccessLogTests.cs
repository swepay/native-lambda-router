using System.Text.Json;
using Amazon.Lambda.APIGatewayEvents;
using Amazon.Lambda.Core;
using NativeMediator;

namespace NativeLambdaRouter.Tests;

/// <summary>
/// Path parameters can hold personal data or bearer-like tokens, so the access line logs the
/// route template and never the path that was requested.
/// </summary>
public sealed class AccessLogTests
{
    private const string TOKEN = "eyJlIjoiYWxpY2VAZXhhbXBsZS5jb20ifQ.c2lnbmF0dXJl";

    private sealed class TokenCommand;

    private sealed class TokenResponse;

    private sealed class TokenFunction(IMediator mediator) : RoutedApiGatewayFunction(mediator)
    {
        protected override void ConfigureRoutes(IRouteBuilder routes)
        {
            routes.MapGet<TokenCommand, TokenResponse>("/v1/unsubscribe/{token}", _ => new TokenCommand())
                .AllowAnonymous();
        }

        protected override Task<object> ExecuteCommandAsync(RouteMatch match, RouteContext context, IMediator mediator)
            => Task.FromResult<object>(new TokenResponse());

        protected override string SerializeResponse(object response) => response switch
        {
            TokenResponse => "{}",
            RouteNotFoundResponse r => JsonSerializer.Serialize(r, RouterJsonContext.Default.RouteNotFoundResponse),
            HealthCheckResponse r => JsonSerializer.Serialize(r, RouterJsonContext.Default.HealthCheckResponse),
            _ => throw new NotSupportedException($"No serializer for {response.GetType().Name}")
        };
    }

    private sealed class CapturingLambdaLogger : ILambdaLogger
    {
        public List<string> Lines { get; } = [];

        public void Log(string message) => Lines.Add(message);

        public void LogLine(string message) => Lines.Add(message);
    }

    private static async Task<List<string>> InvokeAsync(string method, string path)
    {
        var logger = new CapturingLambdaLogger();
        var context = Substitute.For<ILambdaContext>();
        context.Logger.Returns(logger);
        var request = new APIGatewayHttpApiV2ProxyRequest
        {
            RawPath = path,
            RequestContext = new APIGatewayHttpApiV2ProxyRequest.ProxyRequestContext
            {
                Http = new APIGatewayHttpApiV2ProxyRequest.HttpDescription { Method = method, Path = path },
            },
        };

        await new TokenFunction(Substitute.For<IMediator>()).FunctionHandler(request, context);
        return logger.Lines;
    }

    [Fact]
    public async Task MatchedRoute_LogsTheRouteTemplate_NotThePathParameterValue()
    {
        var lines = await InvokeAsync("GET", $"/v1/unsubscribe/{TOKEN}");

        lines.ShouldContain(line => line.Contains("GET /v1/unsubscribe/{token}"));
        lines.ShouldAllBe(line => !line.Contains(TOKEN));
    }

    [Fact]
    public async Task UnmatchedRoute_DoesNotLogTheRequestedPath()
    {
        var lines = await InvokeAsync("GET", $"/v1/unknown/{TOKEN}");

        lines.ShouldContain(line => line.Contains("GET (no matching route)"));
        lines.ShouldAllBe(line => !line.Contains(TOKEN));
    }

    [Fact]
    public async Task HealthCheck_IsLoggedWithoutThePath()
    {
        var lines = await InvokeAsync("GET", "/health");

        lines.ShouldHaveSingleItem().ShouldContain("GET (health check)");
    }
}
