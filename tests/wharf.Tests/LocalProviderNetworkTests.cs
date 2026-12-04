using System.Text;
using System.Text.Json;
using Wharf.Agent;
using Wharf.Copilot;

namespace Wharf.Tests;

public sealed class LocalProviderNetworkTests
{
    [LocalDockerFact]
    public async Task DedicatedRelayAllowsOnlyRegisteredAgentAndPreservesOtherContainers()
    {
        string image = Environment.GetEnvironmentVariable("WHARF_LOCAL_RELAY_TEST_IMAGE") ??
            "wharf-task-env:smoke-go-7a5305107ba6";
        string id = Guid.NewGuid().ToString("N")[..10];
        string intended = $"agent-relay-check-{id}";
        string unrelated = $"relay-unrelated-{id}";
        List<string> created = [];
        string[] initial = (await Docker(["ps", "-q"])).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        await using var upstream = new LocalProviderRelayTests.SyntheticUpstream(cliProtocol: true);
        var provider = new CopilotLocalProvider(
            "relay-test", "http://10.249.249.1:19091/v1", "synthetic-public-model", 24000, 4096,
            RelayUpstream: upstream.Endpoint.AbsoluteUri, RelaySubnet: "10.249.249.0/29");
        await using (LocalProviderNetwork network = await LocalProviderNetwork.CreateAsync(
            provider, "synthetic-token", Console.WriteLine, CancellationToken.None))
        {
            try
            {
                foreach ((string name, string selectedNetwork) in new[]
                         { (intended, network.NetworkName), (unrelated, "bridge") })
                {
                    await Docker(["create", "--name", name, "--network", selectedNetwork,
                        .. name == intended ? new[] { "--dns", "127.0.0.1" } : [],
                        "--label", "com.bartr.wharf.managed=true", "--cap-drop", "ALL",
                        "--security-opt", "no-new-privileges", "--memory", "1g", "--pids-limit", "128",
                        "--entrypoint", "/bin/sh", image, "-c", "exec sleep infinity"]);
                    created.Add(name);
                    await Docker(["start", name]);
                }
                Assert.Equal("DENIED", await Probe(intended, provider.Endpoint, "synthetic-token"));
                await network.AuthorizeAsync(intended, CancellationToken.None);
                Assert.Equal("HTTP 403", await Probe(intended, provider.Endpoint, "wrong-token"));
                Assert.Equal("HTTP 200", await Probe(intended, provider.Endpoint, "synthetic-token"));
                Assert.Equal("DENIED", await Probe(unrelated, provider.Endpoint, "synthetic-token"));
                Assert.Equal("DENIED", await Probe(intended, "http://1.1.1.1:80/v1", "synthetic-token"));
                Assert.Equal("DENIED", await Probe(intended, "http://10.249.249.1:19092/v1", "synthetic-token"));
                Assert.Equal("DNS DENIED", (await Docker(["exec", "-e", "RES_OPTIONS=timeout:1 attempts:1",
                    intended, "python3", "-c", """
                    import socket
                    try:
                        socket.getaddrinfo("example.com", 443, type=socket.SOCK_STREAM)
                    except socket.gaierror:
                        print("DNS DENIED")
                    else:
                        raise RuntimeError("local agent unexpectedly resolved a public hostname")
                    """])).Trim());
                Assert.Equal(1, upstream.Requests);
                ulong before = await network.AgentDeniedPacketsAsync(CancellationToken.None);
                Assert.True(before > 0, "registered-agent denial counter must observe the deliberate blocked probe");
                await VerifyPinnedCli(intended, provider, expectSuccess: true);
                Assert.Equal("synthetic-public-model", upstream.WireModel);
                Assert.False(upstream.ReceivedAuthorization);
                await upstream.DisposeAsync();
                await VerifyPinnedCli(intended, provider, expectSuccess: false);
                Assert.Equal(before, await network.AgentDeniedPacketsAsync(CancellationToken.None));
                Console.WriteLine("OFFLINE: CLI=1.0.119 local-success=yes upstream-failure=explicit unexpected-network-packets=0");
                await network.RevokeAsync(intended, CancellationToken.None);
                Assert.Equal("DENIED", await Probe(intended, provider.Endpoint, "synthetic-token"));
                Console.WriteLine("ISOLATION: authorized=200 wrong-bearer=403 unrelated=denied public-egress=denied public-dns=denied revoked=denied");
            }
            finally
            {
                foreach (string container in created)
                    await Docker(["rm", "--force", container]);
            }
        }
        string[] final = (await Docker(["ps", "-q"])).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.All(initial, container => Assert.Contains(container, final));
        Console.WriteLine($"ISOLATION: original running containers preserved={initial.Length}");
    }

    [LocalDockerFact]
    public async Task FailedAndCancelledRelayCreationRemoveTheirOwnedNetworks()
    {
        string initial = await Docker(["network", "ls", "--no-trunc", "--filter",
            "label=com.bartr.wharf.local-relay", "--format", "{{.ID}}"]);
        var provider = new CopilotLocalProvider(
            "relay-test", "http://10.249.249.1:19091/v1", "synthetic-public-model", 24000, 4096,
            RelayUpstream: "http://127.0.0.1:19090/v1", RelaySubnet: "10.249.249.0/29");
        await Assert.ThrowsAsync<CopilotAdapterException>(() => LocalProviderNetwork.CreateAsync(
            provider, "", Console.WriteLine, CancellationToken.None));
        using var cancellation = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => LocalProviderNetwork.CreateAsync(
            provider, "synthetic-token", message =>
            {
                Console.WriteLine(message);
                if (message.StartsWith("local relay ready", StringComparison.Ordinal))
                    cancellation.Cancel();
            }, cancellation.Token));
        Assert.Equal(initial, await Docker(["network", "ls", "--no-trunc", "--filter",
            "label=com.bartr.wharf.local-relay", "--format", "{{.ID}}"]));
    }

    private static async Task<string> Probe(string container, string endpoint, string token)
    {
        const string program = """
            import http.client, os, urllib.parse
            u = urllib.parse.urlparse(os.environ["RELAY_TEST_ENDPOINT"])
            c = http.client.HTTPConnection(u.hostname, u.port, timeout=2)
            try:
                c.request("GET", "/v1/models", headers={"Authorization": "Bearer " + os.environ["RELAY_TEST_TOKEN"]})
                r = c.getresponse()
                r.read()
                print("HTTP", r.status)
            except (OSError, http.client.HTTPException):
                print("DENIED")
            finally:
                c.close()
            """;
        DockerProcessResult result = await DockerAgentProcess.RunAsync(
            ["exec", "-e", "RELAY_TEST_TOKEN", "-e", $"RELAY_TEST_ENDPOINT={endpoint}",
                container, "python3", "-c", program],
            "RELAY_TEST_TOKEN", token, CancellationToken.None);
        Assert.Equal(0, result.ExitCode);
        return result.StandardOutput.Trim();
    }

    private static async Task VerifyPinnedCli(string container, CopilotLocalProvider provider, bool expectSuccess)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(120));
        if (expectSuccess)
        {
            await Docker(["cp", "/usr/local/bin/copilot", $"{container}:/tmp/copilot"]);
            string version = await Docker(["exec", container, "/tmp/copilot", "--version"]);
            Assert.Contains("1.0.119", version);
            await Docker(["exec", container, "/bin/bash", "-lc",
                "mkdir -p /workspace /home/wharf /logs/agent && " +
                "printf 'synthetic public fixture\\n' >/workspace/public.txt && " +
                "chmod 0777 /workspace /home/wharf /logs/agent"]);
        }
        string credential = Path.GetTempFileName();
        try
        {
            await File.WriteAllTextAsync(credential, "synthetic-token");
            CopilotInvocation invocation = await new CopilotAdapter(
                new UnusedProbe(), executable: "/tmp/copilot").PrepareAsync(new CopilotAdapterOptions(
                    "1.0.119", "relay-test", "default", "default", [],
                    new(CopilotCredentialSourceKind.File, credential), [],
                    new HashSet<string>(), provider), timeout.Token);
            invocation = invocation with
            {
                Arguments = invocation.Arguments.Concat(["--prompt=Reply exactly OFFLINE_LOCAL_OK"]).ToArray()
            };
            var request = new AgentExecutionRequest("synthetic", "synthetic", "/tmp", "/tmp", "synthetic",
                invocation, []);
            DockerProcessResult result = await DockerAgentProcess.RunAsync(
                DockerAgentRunner.BuildAgentArguments(request, container), "COPILOT_PROVIDER_BEARER_TOKEN",
                invocation.CredentialValue, timeout.Token);
            string stdout = await Docker(["exec", container, "cat", "/logs/agent/stdout.log"]);
            string stderr = await Docker(["exec", container, "cat", "/logs/agent/stderr.log"]);
            Assert.DoesNotContain("synthetic-token", stdout + stderr);
            if (expectSuccess)
            {
                Assert.True(result.ExitCode == 0, $"CLI failed: {stderr}");
                Assert.Contains("OFFLINE_LOCAL_OK", stdout);
            }
            else
            {
                Assert.NotEqual(0, result.ExitCode);
                Assert.DoesNotContain("OFFLINE_LOCAL_OK", stdout);
                Assert.Contains("Request failed", stdout + stderr, StringComparison.OrdinalIgnoreCase);
            }
        }
        finally
        {
            File.Delete(credential);
        }
    }

    private sealed class UnusedProbe : ICopilotCliProbe
    {
        public Task<CopilotCliVersion> GetVersionAsync(CancellationToken cancellationToken) =>
            throw new InvalidOperationException("offline pinned CLI must not probe a hosted registry");
    }

    private static Task<string> Docker(IReadOnlyList<string> arguments) =>
        LocalProviderNetwork.DockerAsync(arguments, CancellationToken.None);

    private sealed class LocalDockerFactAttribute : FactAttribute
    {
        public LocalDockerFactAttribute()
        {
            if (Environment.GetEnvironmentVariable("WHARF_LOCAL_RELAY_INTEGRATION_TESTS") != "1")
                Skip = "requires explicit local Docker/firewall integration authorization";
        }
    }
}
