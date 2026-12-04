using System.Diagnostics;
using System.Net;
using System.Text.Json;
using System.Collections.Concurrent;
using System.ComponentModel;

namespace Wharf.Copilot;

internal sealed class LocalProviderNetwork : IAsyncDisposable, IDisposable
{
    private readonly string table = $"wharf_local_{Guid.NewGuid():N}";
    private readonly string bridge = $"wlp{Guid.NewGuid():N}"[..15];
    private readonly ConcurrentDictionary<string, IPAddress> sources = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim admission = new(1, 1);
    private readonly Action<string> report;
    private string? networkId;
    private bool networkCreationAttempted;
    private bool firewallCreationAttempted;
    private bool firewallCreated;
    private LocalProviderRelay? relay;

    public string NetworkName { get; } = $"wharf-local-{Guid.NewGuid():N}";

    private LocalProviderNetwork(Action<string> report) => this.report = report;

    public static async Task<LocalProviderNetwork> CreateAsync(
        CopilotLocalProvider provider,
        string bearer,
        Action<string> report,
        CancellationToken cancellationToken)
    {
        provider.Validate("copilot", CopilotLocalProvider.SupportedCliVersion);
        if (provider.RelaySubnet is null || provider.RelayUpstream is null)
            throw new CopilotAdapterException(
                $"{CopilotLocalProvider.LiveExecutionBlockedMessage}; configure relayUpstream and relaySubnet");
        if (!OperatingSystem.IsLinux() ||
            Environment.GetEnvironmentVariable("DOCKER_HOST") is { } host && !host.StartsWith("unix://", StringComparison.Ordinal))
            throw new CopilotAdapterException("managed local relay requires Linux and a local Unix-socket Docker daemon");
        string transport = await DockerAsync(
            ["context", "inspect", "--format", "{{.Endpoints.docker.Host}}"], cancellationToken);
        if (!transport.Trim().StartsWith("unix://", StringComparison.Ordinal))
            throw new CopilotAdapterException("managed local relay requires a local Unix-socket Docker context");
        IPNetwork subnet = IPNetwork.Parse(provider.RelaySubnet);
        string routes = await CommandAsync("ip", ["-j", "-4", "route", "show", "table", "all"], null, cancellationToken);
        using (JsonDocument document = JsonDocument.Parse(routes))
        {
            foreach (JsonElement route in document.RootElement.EnumerateArray())
            {
                string? destination = route.TryGetProperty("dst", out JsonElement dst) ? dst.GetString() : null;
                if (destination is null or "default")
                    continue;
                if (!destination.Contains('/'))
                    destination += "/32";
                if (!IPNetwork.TryParse(destination, out IPNetwork existing))
                    throw new CopilotAdapterException("cannot validate host route against relay subnet");
                if (existing.Contains(subnet.BaseAddress) || subnet.Contains(existing.BaseAddress))
                    throw new CopilotAdapterException("relay subnet overlaps an existing host route; choose an unused subnet");
            }
        }
        var owned = new LocalProviderNetwork(report);
        Uri endpoint = new(provider.Endpoint);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            owned.networkCreationAttempted = true;
            // Settle each resource transaction before honoring cancellation so its ownership is known.
            owned.networkId = (await DockerAsync(
                ["network", "create", "--internal", "--subnet", provider.RelaySubnet,
                    "--gateway", endpoint.Host, "--opt", $"com.docker.network.bridge.name={owned.bridge}",
                    "--label", "com.bartr.wharf.managed=true",
                    "--label", $"com.bartr.wharf.local-relay={owned.table}", owned.NetworkName],
                CancellationToken.None)).Trim();
            cancellationToken.ThrowIfCancellationRequested();
            owned.firewallCreationAttempted = true;
            await NftAsync($$"""
                create table inet {{owned.table}}
                add set inet {{owned.table}} agents { type ipv4_addr; }
                add counter inet {{owned.table}} agent_denied
                add chain inet {{owned.table}} input { type filter hook input priority -10; policy accept; }
                add rule inet {{owned.table}} input ip daddr {{endpoint.Host}} tcp dport {{endpoint.Port}} iifname "{{owned.bridge}}" ip saddr @agents accept
                add rule inet {{owned.table}} input iifname "{{owned.bridge}}" ip saddr @agents counter name agent_denied drop
                add rule inet {{owned.table}} input ip daddr {{endpoint.Host}} tcp dport {{endpoint.Port}} counter drop
                add rule inet {{owned.table}} input iifname "{{owned.bridge}}" counter drop
                add chain inet {{owned.table}} forward { type filter hook forward priority -10; policy accept; }
                add rule inet {{owned.table}} forward iifname "{{owned.bridge}}" ip saddr @agents counter name agent_denied drop
                add rule inet {{owned.table}} forward iifname "{{owned.bridge}}" counter drop
                add rule inet {{owned.table}} forward oifname "{{owned.bridge}}" counter drop

                """, CancellationToken.None);
            owned.firewallCreated = true;
            cancellationToken.ThrowIfCancellationRequested();
            owned.relay = new LocalProviderRelay(endpoint, new Uri(provider.RelayUpstream), bearer, report);
            string listeners = await CommandAsync(
                "ss", ["-H", "-ltn", $"sport = :{endpoint.Port}"], null, cancellationToken);
            string[] bound = listeners.Split('\n', StringSplitOptions.RemoveEmptyEntries);
            if (bound.Length != 1 || !bound[0].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
                    .Contains($"{endpoint.Host}:{endpoint.Port}", StringComparer.Ordinal))
                throw new CopilotAdapterException("relay listener is not confined to its dedicated private gateway");
            report($"local relay ready network={owned.NetworkName} endpoint={provider.Endpoint} upstream=loopback-only");
            cancellationToken.ThrowIfCancellationRequested();
            return owned;
        }
        catch
        {
            await owned.DisposeAsync();
            throw;
        }
    }

    public async Task AuthorizeAsync(string containerName, CancellationToken cancellationToken)
    {
        if (!containerName.StartsWith("agent-", StringComparison.Ordinal))
            throw new CopilotAdapterException("relay authorizes only explicitly registered Wharf agent containers");
        await admission.WaitAsync(cancellationToken);
        try
        {
            if (sources.ContainsKey(containerName))
                return;
            string identity = await DockerAsync(
                ["inspect", "--format", "{{index .Config.Labels \"com.bartr.wharf.managed\"}}|" +
                    $"{{{{(index .NetworkSettings.Networks \"{NetworkName}\").IPAddress}}}}", containerName],
                cancellationToken);
            string[] parts = identity.Trim().Split('|');
            if (parts.Length != 2 || parts[0] != "true" || !IPAddress.TryParse(parts[1], out IPAddress? address))
                throw new CopilotAdapterException("relay agent ownership or dedicated-network identity is invalid");
            await NftAsync($"add element inet {table} agents {{ {address} }}\n", cancellationToken);
            sources[containerName] = address;
            relay!.Authorize(address);
            report($"local relay authorized container={containerName} source={address}");
        }
        finally
        {
            admission.Release();
        }
    }

    public async Task RevokeAsync(string containerName, CancellationToken cancellationToken)
    {
        await admission.WaitAsync(cancellationToken);
        try
        {
            if (!sources.TryRemove(containerName, out IPAddress? address))
                return;
            relay!.Revoke(address);
            await NftAsync($"delete element inet {table} agents {{ {address} }}\n", cancellationToken);
            report($"local relay revoked container={containerName}");
        }
        finally
        {
            admission.Release();
        }
    }

    public bool IsAuthorized(string? containerName) =>
        containerName is not null && sources.ContainsKey(containerName);

    public async Task RevokeAfterExecutionAsync(string containerName)
    {
        try
        {
            await RevokeAsync(containerName, CancellationToken.None);
        }
        catch (CopilotAdapterException exception)
        {
            report($"local relay authorization cleanup failed: {exception.Message}");
        }
    }

    internal async Task<ulong> AgentDeniedPacketsAsync(CancellationToken cancellationToken)
    {
        string json = await CommandAsync(
            "sudo", ["-A", "nft", "-j", "list", "table", "inet", table], null, cancellationToken);
        using JsonDocument document = JsonDocument.Parse(json);
        foreach (JsonElement item in document.RootElement.GetProperty("nftables").EnumerateArray())
            if (item.TryGetProperty("counter", out JsonElement counter) &&
                counter.GetProperty("name").GetString() == "agent_denied")
                return counter.GetProperty("packets").GetUInt64();
        throw new CopilotAdapterException("relay agent-egress counter is missing");
    }

    public async ValueTask DisposeAsync()
    {
        sources.Clear();
        try
        {
            if (relay is not null)
                await relay.DisposeAsync();
        }
        finally
        {
            if (firewallCreationAttempted)
            {
                try
                {
                    if (!firewallCreated)
                    {
                        string json = await CommandAsync(
                            "sudo", ["-A", "nft", "-j", "list", "tables"], null, CancellationToken.None);
                        using JsonDocument document = JsonDocument.Parse(json);
                        firewallCreated = document.RootElement.GetProperty("nftables").EnumerateArray().Any(item =>
                            item.TryGetProperty("table", out JsonElement entry) &&
                            entry.GetProperty("family").GetString() == "inet" &&
                            entry.GetProperty("name").GetString() == table);
                    }
                    if (firewallCreated)
                        await NftAsync($"delete table inet {table}\n", CancellationToken.None);
                }
                catch (Exception exception) when (exception is CopilotAdapterException or JsonException)
                {
                    report($"local relay firewall cleanup failed: {exception.Message}");
                }
            }
            if (networkCreationAttempted)
            {
                try
                {
                    if (networkId is null)
                    {
                        string identities = await DockerAsync(
                            ["network", "ls", "--no-trunc", "--filter",
                                $"label=com.bartr.wharf.local-relay={table}", "--format", "{{.ID}}|{{.Name}}"],
                            CancellationToken.None);
                        string[] matches = identities.Split('\n', StringSplitOptions.RemoveEmptyEntries);
                        if (matches.Length > 0)
                        {
                            string[] identity = matches[0].Trim().Split('|');
                            if (matches.Length != 1 || identity.Length != 2 || identity[1] != NetworkName ||
                                identity[0].Length != 64 || !identity[0].All(char.IsAsciiHexDigit))
                                throw new CopilotAdapterException("relay network cleanup ownership is ambiguous");
                            networkId = identity[0];
                        }
                    }
                    if (networkId is not null)
                        await DockerAsync(["network", "rm", networkId], CancellationToken.None);
                }
                catch (CopilotAdapterException exception)
                {
                    report($"local relay network cleanup failed: {exception.Message}");
                }
            }
            admission.Dispose();
        }
    }

    public void Dispose() => DisposeAsync().AsTask().GetAwaiter().GetResult();

    internal static Task<string> DockerAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken) =>
        CommandAsync("docker", arguments, null, cancellationToken);

    private static Task<string> NftAsync(string rules, CancellationToken cancellationToken) =>
        CommandAsync("sudo", ["-A", "nft", "-f", "-"], rules, cancellationToken);

    private static async Task<string> CommandAsync(
        string executable, IReadOnlyList<string> arguments, string? input, CancellationToken cancellationToken)
    {
        var start = new ProcessStartInfo(executable)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = input is not null,
            UseShellExecute = false
        };
        foreach (string argument in arguments)
            start.ArgumentList.Add(argument);
        using Process process = StartCommand(start);
        Task<string> stdout = process.StandardOutput.ReadToEndAsync(cancellationToken);
        Task<string> stderr = process.StandardError.ReadToEndAsync(cancellationToken);
        try
        {
            if (input is not null)
            {
                await process.StandardInput.WriteAsync(input.AsMemory(), cancellationToken);
                process.StandardInput.Close();
            }
            await process.WaitForExitAsync(cancellationToken);
            string output = await stdout;
            string error = await stderr;
            if (process.ExitCode != 0)
                throw new CopilotAdapterException($"relay resource command failed ({executable}): {error.Trim()}");
            return output;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            if (!process.HasExited)
                process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync(CancellationToken.None);
            throw;
        }
        catch (IOException exception)
        {
            throw new CopilotAdapterException($"relay resource command I/O failed ({executable}): {exception.Message}");
        }
    }

    private static Process StartCommand(ProcessStartInfo start)
    {
        try
        {
            return Process.Start(start) ??
                throw new CopilotAdapterException($"could not start relay resource command: {start.FileName}");
        }
        catch (Exception exception) when (exception is Win32Exception or IOException)
        {
            throw new CopilotAdapterException(
                $"could not start relay resource command ({start.FileName}): {exception.Message}");
        }
    }
}
