using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;

namespace Wharf.Copilot;

internal sealed class LocalProviderRelay : IAsyncDisposable
{
    private readonly HttpListener listener = new();
    private readonly HttpClient client;
    private readonly Uri upstream;
    private readonly byte[] bearerHash;
    private readonly ConcurrentDictionary<IPAddress, byte> sources = new();
    private readonly CancellationTokenSource stopping = new();
    private readonly List<Task> requests = [];
    private readonly Action<string> report;
    private readonly Task serving;

    public LocalProviderRelay(Uri endpoint, Uri upstream, string bearer, Action<string> report)
    {
        new CopilotLocalProvider("relay", endpoint.AbsoluteUri, "relay", 1, 1)
            .Validate("copilot", CopilotLocalProvider.SupportedCliVersion);
        if (endpoint.Scheme != "http" ||
            !IPAddress.TryParse(upstream.IdnHost, out IPAddress? upstreamAddress) ||
            !IPAddress.IsLoopback(upstreamAddress) || upstream.Scheme != "http" ||
            upstream.AbsolutePath != "/v1" || upstream.Query.Length != 0 ||
            upstream.Fragment.Length != 0 || upstream.UserInfo.Length != 0)
            throw new CopilotAdapterException("relay requires a private HTTP listener and a fixed loopback HTTP /v1 upstream");
        if (string.IsNullOrWhiteSpace(bearer) || bearer.Any(char.IsWhiteSpace) || bearer.Any(char.IsControl))
            throw new CopilotAdapterException("relay requires one nonempty bearer token");
        this.upstream = upstream;
        this.report = report;
        bearerHash = SHA256.HashData(Encoding.UTF8.GetBytes(bearer));
        client = new HttpClient(new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseProxy = false,
            ConnectTimeout = TimeSpan.FromSeconds(10)
        })
        {
            Timeout = Timeout.InfiniteTimeSpan
        };
        listener.Prefixes.Add($"{endpoint.GetLeftPart(UriPartial.Authority)}/");
        try
        {
            listener.Start();
        }
        catch
        {
            listener.Close();
            client.Dispose();
            stopping.Dispose();
            throw;
        }
        serving = ServeAsync();
    }

    public void Authorize(IPAddress address) => sources[Normalize(address)] = 0;

    public void Revoke(IPAddress address) => sources.TryRemove(Normalize(address), out _);

    public async ValueTask DisposeAsync()
    {
        stopping.Cancel();
        listener.Close();
        try
        {
            await serving;
            await Task.WhenAll(requests);
        }
        finally
        {
            client.Dispose();
            stopping.Dispose();
            CryptographicOperations.ZeroMemory(bearerHash);
        }
    }

    private async Task ServeAsync()
    {
        try
        {
            while (!stopping.IsCancellationRequested)
            {
                HttpListenerContext context = await listener.GetContextAsync().WaitAsync(stopping.Token);
                requests.Add(HandleAsync(context));
            }
        }
        catch (OperationCanceledException) when (stopping.IsCancellationRequested)
        {
        }
        catch (HttpListenerException) when (stopping.IsCancellationRequested)
        {
        }
        catch (ObjectDisposedException) when (stopping.IsCancellationRequested)
        {
        }
    }

    private async Task HandleAsync(HttpListenerContext context)
    {
        try
        {
            string authorization = context.Request.Headers["Authorization"] ?? "";
            string supplied = authorization.StartsWith("Bearer ", StringComparison.Ordinal)
                ? authorization["Bearer ".Length..]
                : "";
            bool authenticated = CryptographicOperations.FixedTimeEquals(
                bearerHash, SHA256.HashData(Encoding.UTF8.GetBytes(supplied)));
            if (context.Request.RemoteEndPoint is not { } peer ||
                !sources.ContainsKey(Normalize(peer.Address)) || !authenticated)
            {
                context.Response.StatusCode = 403;
                return;
            }

            string? path = context.Request.Url?.AbsolutePath;
            bool allowed = context.Request.HttpMethod == "GET" && path == "/v1/models" ||
                context.Request.HttpMethod == "POST" && path == "/v1/chat/completions";
            if (!allowed || context.Request.Url?.Query.Length != 0)
            {
                context.Response.StatusCode = 404;
                return;
            }
            using var request = new HttpRequestMessage(
                new HttpMethod(context.Request.HttpMethod),
                new Uri(upstream.GetLeftPart(UriPartial.Authority) + path));
            if (context.Request.HttpMethod == "POST")
            {
                if (!MediaTypeHeaderValue.TryParse(context.Request.ContentType, out MediaTypeHeaderValue? type) ||
                    type.MediaType != "application/json")
                {
                    context.Response.StatusCode = 415;
                    return;
                }
                request.Content = new StreamContent(context.Request.InputStream);
                request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
            }
            using HttpResponseMessage response = await client.SendAsync(
                request, HttpCompletionOption.ResponseHeadersRead, stopping.Token);
            if ((int)response.StatusCode is >= 300 and < 400)
                throw new HttpRequestException("relay upstream redirect refused");
            context.Response.StatusCode = (int)response.StatusCode;
            context.Response.ContentType = response.Content.Headers.ContentType?.ToString() ?? "application/json";
            context.Response.SendChunked = true;
            await using Stream content = await response.Content.ReadAsStreamAsync(stopping.Token);
            await content.CopyToAsync(context.Response.OutputStream, stopping.Token);
        }
        catch (HttpRequestException)
        {
            report("local provider relay upstream unavailable; no fallback attempted");
            await WriteFailureAsync(context);
        }
        catch (OperationCanceledException) when (stopping.IsCancellationRequested)
        {
            report("local provider relay request cancelled");
        }
        catch (IOException)
        {
            report("local provider relay connection interrupted");
            context.Response.Abort();
        }
        catch (HttpListenerException)
        {
            report("local provider relay client disconnected");
            context.Response.Abort();
        }
        finally
        {
            context.Response.Close();
        }
    }

    private static async Task WriteFailureAsync(HttpListenerContext context)
    {
        context.Response.StatusCode = 502;
        context.Response.ContentType = "text/plain";
        try
        {
            await context.Response.OutputStream.WriteAsync(
                "local provider relay upstream unavailable; no fallback attempted"u8.ToArray());
        }
        catch (HttpListenerException)
        {
            context.Response.Abort();
        }
        catch (IOException)
        {
            context.Response.Abort();
        }
    }

    private static IPAddress Normalize(IPAddress address) =>
        address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;
}
