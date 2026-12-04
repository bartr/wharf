using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text.Json;
using Wharf.Copilot;

namespace Wharf.Tests;

public sealed class LocalProviderRelayTests
{
    [Fact]
    public async Task RelayRequiresBothAuthorizedSourceAndBearerAndStripsAuthentication()
    {
        await using var upstream = new SyntheticUpstream();
        Uri endpoint = FreeEndpoint();
        await using var relay = new LocalProviderRelay(endpoint, upstream.Endpoint, "synthetic-token", _ => { });
        using var client = Client();
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(new Uri(endpoint, "/v1/models"))).StatusCode);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "synthetic-token");
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(new Uri(endpoint, "/v1/models"))).StatusCode);
        relay.Authorize(IPAddress.Loopback);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "wrong-token");
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(new Uri(endpoint, "/v1/models"))).StatusCode);
        Assert.Equal(0, upstream.Requests);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "synthetic-token");
        using HttpResponseMessage accepted = await client.PostAsync(new Uri(endpoint, "/v1/chat/completions"),
            new StringContent("{}", System.Text.Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
        Assert.Equal("data: synthetic-public-response\n\n", await accepted.Content.ReadAsStringAsync());
        Assert.False(upstream.ReceivedAuthorization);
        relay.Revoke(IPAddress.Loopback);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(new Uri(endpoint, "/v1/models"))).StatusCode);
        Assert.Equal(1, upstream.Requests);
    }

    [Fact]
    public async Task DifferentSourceIsDeniedEvenWithCorrectBearer()
    {
        await using var upstream = new SyntheticUpstream();
        Uri endpoint = FreeEndpoint();
        await using var relay = new LocalProviderRelay(endpoint, upstream.Endpoint, "synthetic-token", _ => { });
        relay.Authorize(IPAddress.Loopback);
        using var handler = new SocketsHttpHandler
        {
            UseProxy = false,
            ConnectCallback = async (context, cancellationToken) =>
            {
                var socket = new Socket(SocketType.Stream, ProtocolType.Tcp);
                try
                {
                    socket.Bind(new IPEndPoint(IPAddress.Parse("127.0.0.2"), 0));
                    await socket.ConnectAsync(context.DnsEndPoint, cancellationToken);
                    return new NetworkStream(socket, ownsSocket: true);
                }
                catch
                {
                    socket.Dispose();
                    throw;
                }
            }
        };
        using var client = new HttpClient(handler);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "synthetic-token");
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(new Uri(endpoint, "/v1/models"))).StatusCode);
        Assert.Equal(0, upstream.Requests);
    }

    [Theory]
    [InlineData("/v1/models?token=synthetic")]
    [InlineData("/v1/other")]
    [InlineData("/v1/chat/completions")]
    public async Task RelayDoesNotBecomeAnArbitraryProxy(string path)
    {
        await using var upstream = new SyntheticUpstream();
        Uri endpoint = FreeEndpoint();
        await using var relay = new LocalProviderRelay(endpoint, upstream.Endpoint, "synthetic-token", _ => { });
        relay.Authorize(IPAddress.Loopback);
        using var client = Client();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "synthetic-token");
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(new Uri(endpoint, path))).StatusCode);
        Assert.Equal(0, upstream.Requests);
    }

    [Fact]
    public async Task UpstreamFailureIsExplicitAndHasNoSuccessFallback()
    {
        Uri unavailable = FreeEndpoint();
        Uri endpoint = FreeEndpoint();
        List<string> messages = [];
        await using var relay = new LocalProviderRelay(endpoint, unavailable, "synthetic-token", messages.Add);
        relay.Authorize(IPAddress.Loopback);
        using var client = Client();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "synthetic-token");
        using HttpResponseMessage failed = await client.GetAsync(new Uri(endpoint, "/v1/models"));
        Assert.Equal(HttpStatusCode.BadGateway, failed.StatusCode);
        Assert.Contains("no fallback attempted", await failed.Content.ReadAsStringAsync());
        Assert.Single(messages);
        Assert.DoesNotContain("synthetic-token", messages[0]);
    }

    [Fact]
    public async Task UpstreamRedirectIsNotFollowedOrPassedToTheAgent()
    {
        await using var upstream = new SyntheticUpstream(redirect: true);
        Uri endpoint = FreeEndpoint();
        await using var relay = new LocalProviderRelay(endpoint, upstream.Endpoint, "synthetic-token", _ => { });
        relay.Authorize(IPAddress.Loopback);
        using var client = Client();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "synthetic-token");
        using HttpResponseMessage failed = await client.GetAsync(new Uri(endpoint, "/v1/models"));
        Assert.Equal(HttpStatusCode.BadGateway, failed.StatusCode);
        Assert.Null(failed.Headers.Location);
        Assert.Equal(1, upstream.Requests);
    }

    internal static Uri FreeEndpoint()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return new Uri($"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/v1");
    }

    private static HttpClient Client() => new(new SocketsHttpHandler
    {
        UseProxy = false,
        AllowAutoRedirect = false
    });

    internal sealed class SyntheticUpstream : IAsyncDisposable
    {
        private readonly HttpListener listener = new();
        private readonly Task serving;
        public Uri Endpoint { get; } = FreeEndpoint();
        public int Requests { get; private set; }
        public bool ReceivedAuthorization { get; private set; }
        public string? WireModel { get; private set; }

        public SyntheticUpstream(bool redirect = false, bool cliProtocol = false)
        {
            listener.Prefixes.Add($"{Endpoint.GetLeftPart(UriPartial.Authority)}/");
            listener.Start();
            serving = ServeAsync(redirect, cliProtocol);
        }

        private async Task ServeAsync(bool redirect, bool cliProtocol)
        {
            try
            {
                while (listener.IsListening)
                {
                    HttpListenerContext context = await listener.GetContextAsync();
                    Requests++;
                    ReceivedAuthorization |= context.Request.Headers["Authorization"] is not null;
                    if (cliProtocol && context.Request.HttpMethod == "POST")
                    {
                        using JsonDocument body = await JsonDocument.ParseAsync(context.Request.InputStream);
                        WireModel = body.RootElement.GetProperty("model").GetString();
                    }
                    if (redirect)
                    {
                        context.Response.StatusCode = 302;
                        context.Response.RedirectLocation = "https://public-provider.invalid/v1/models";
                    }
                    else
                    {
                        string response;
                        if (cliProtocol && context.Request.HttpMethod == "GET")
                        {
                            context.Response.ContentType = "application/json";
                            response = """{"object":"list","data":[{"id":"synthetic-public-model","object":"model"}]}""";
                        }
                        else
                        {
                            context.Response.ContentType = "text/event-stream";
                            response = cliProtocol
                                ? """
                                  data: {"id":"synthetic","object":"chat.completion.chunk","model":"synthetic-public-model","choices":[{"index":0,"delta":{"role":"assistant","content":"OFFLINE_LOCAL_OK"},"finish_reason":null}]}

                                  data: {"id":"synthetic","object":"chat.completion.chunk","model":"synthetic-public-model","choices":[{"index":0,"delta":{},"finish_reason":"stop"}]}

                                  data: [DONE]


                                  """
                                : "data: synthetic-public-response\n\n";
                        }
                        await context.Response.OutputStream.WriteAsync(System.Text.Encoding.UTF8.GetBytes(response));
                    }
                    context.Response.Close();
                }
            }
            catch (HttpListenerException) when (!listener.IsListening)
            {
            }
            catch (ObjectDisposedException) when (!listener.IsListening)
            {
            }
        }

        public async ValueTask DisposeAsync()
        {
            listener.Close();
            await serving;
        }
    }
}
