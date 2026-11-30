using System.Text.Json;

namespace Wharf.Kubernetes;

internal sealed class KubernetesPolicyProof : IAsyncDisposable
{
    private readonly KubernetesSmokeBackend backend;
    private readonly KubectlTransport transport;
    private readonly string ns;
    private readonly KubernetesResource namespaceResource;
    private readonly KubernetesResource verifier;
    private readonly KubernetesResourceLease endpoint;
    private readonly KubernetesResourceLease control;
    private readonly string ip;
    private readonly KubernetesResource policy;
    private readonly KubernetesResourceLease policyLease;
    private readonly TimeSpan watchTimeout;
    private readonly CancellationTokenSource lifetime = new();
    private readonly SemaphoreSlim checks = new(1);
    private readonly List<Task> watches = [];
    private Task? monitor;
    private bool disposing;
    public CancellationToken Token => lifetime.Token;

    private KubernetesPolicyProof(KubernetesSmokeBackend backend, KubectlTransport transport, string ns,
        KubernetesResource namespaceResource, KubernetesResource verifier, KubernetesResourceLease endpoint,
        KubernetesResourceLease control, string ip, KubernetesResource policy, TimeSpan watchTimeout)
    {
        this.backend = backend;
        this.transport = transport;
        this.ns = ns;
        this.namespaceResource = namespaceResource;
        this.verifier = verifier;
        this.endpoint = endpoint;
        this.control = control;
        this.ip = ip;
        this.policy = policy;
        policyLease = backend.RegisterLease(policy);
        this.watchTimeout = watchTimeout;
    }

    public static async Task<KubernetesPolicyProof> CreateAsync(
        KubernetesSmokeBackend backend, KubectlTransport transport, string ns, KubernetesResource namespaceResource,
        KubernetesResource verifier, CancellationToken cancellationToken, TimeSpan timeout)
    {
        KubernetesResourceLease endpoint = await backend.CreatePodAsync(
            $"endpoint-{Guid.NewGuid():N}"[..25], "endpoint", verifier.Identity,
            KubernetesScripts.Endpoint, null, cancellationToken);
        KubernetesResourceLease control = await backend.CreatePodAsync(
            $"control-{Guid.NewGuid():N}"[..25], "control", verifier.Identity,
            KubernetesScripts.Reaper, null, cancellationToken);
        using JsonDocument endpointJson = await transport.JsonAsync(ns,
            ["get", "pod", endpoint.Resource.Name, "-o", "json"], cancellationToken: cancellationToken);
        string ip = endpointJson.RootElement.GetProperty("status").GetProperty("podIP").GetString()!;
        using JsonDocument nodes = await transport.JsonAsync(null, ["get", "nodes", "-o", "json"],
            cancellationToken: cancellationToken);
        if (nodes.RootElement.GetProperty("items").EnumerateArray().Any(node =>
            node.GetProperty("status").GetProperty("addresses").EnumerateArray().Any(address =>
                address.GetProperty("address").GetString() == ip)))
            throw new KubernetesException("network endpoint is a node address", "Policy");
        await ProbeAsync(backend, verifier.Name, ip, "connected", cancellationToken);
        await ProbeAsync(backend, control.Resource.Name, ip, "connected", cancellationToken);
        string name = "deny-" + verifier.Name;
        using JsonDocument created = await transport.JsonAsync(ns, ["create", "-f", "-", "-o", "json"], new
        {
            apiVersion = "networking.k8s.io/v1",
            kind = "NetworkPolicy",
            metadata = new
            {
                name,
                @namespace = ns,
                labels = new Dictionary<string, string>
                {
                    ["wharf.dev/owner"] = ns
                }
            },
            spec = new
            {
                podSelector = new
                {
                    matchLabels = new Dictionary<string, string>
                    {
                        ["wharf.dev/owner"] = ns,
                        ["wharf.dev/role"] = "verifier"
                    }
                },
                policyTypes = new[] { "Egress" },
                egress = Array.Empty<object>()
            }
        }, cancellationToken);
        var resource = new KubernetesResource("NetworkPolicy", name,
            created.RootElement.GetProperty("metadata").GetProperty("uid").GetString()!, "deny-egress", verifier.Identity);
        backend.Record("resource", resource);
        var proof = new KubernetesPolicyProof(backend, transport, ns, namespaceResource,
            verifier, endpoint, control, ip, resource, timeout);
        try
        {
            await proof.StartWatchAsync("networkpolicies", resource, cancellationToken);
            await proof.StartWatchAsync("pod/" + verifier.Name, verifier, cancellationToken);
            await proof.StartWatchAsync("namespace/" + ns, namespaceResource, cancellationToken);
            // Policy installation is asynchronous. Require repeated fresh controls after propagation.
            bool denied = false;
            for (int attempt = 0; attempt < 20; attempt++)
            {
                await proof.ReconcileAsync(cancellationToken);
                await ProbeAsync(backend, control.Resource.Name, ip, "connected", cancellationToken);
                string actual = await ProbeValueAsync(backend, verifier.Name, ip, cancellationToken);
                if (actual == "denied") { denied = true; break; }
                await Task.Delay(500, cancellationToken);
            }
            if (!denied)
                throw new KubernetesException("deny-egress policy did not enforce the tested path", "Policy");
            for (int i = 0; i < 3; i++)
                await proof.CheckAsync(cancellationToken);
            backend.Record("policy-admitted", new
            {
                verifier,
                endpoint = endpoint.Resource,
                control = control.Resource,
                ip,
                policy = resource,
                boundary = "experimental-tested-deny-egress"
            });
            proof.monitor = proof.MonitorAsync();
            return proof;
        }
        catch
        {
            await proof.CloseAsync(release: true);
            throw;
        }
    }

    private async Task StartWatchAsync(string resourceName, KubernetesResource expected,
        CancellationToken cancellationToken)
    {
        var initial = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        bool handshake = false;
        Task watch = ObserveAsync();
        watches.Add(watch);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, Token);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        try { await initial.Task.WaitAsync(timeout.Token); }
        catch (OperationCanceledException)
        {
            throw new KubernetesException("Kubernetes watch handshake was not established", "Policy");
        }

        async Task ObserveAsync()
        {
            try
            {
                await transport.WatchAsync(ns, resourceName, frame =>
                {
                    backend.Record("watch", new { resourceName, frame });
                    if (frame.Uid != expected.Uid || frame.Name != expected.Name ||
                        frame.Type != "ADDED" || handshake)
                    {
                        Invalidate("resource watch observed interference");
                        return;
                    }
                    handshake = true;
                    initial.TrySetResult();
                }, Token, watchTimeout);
            }
            catch (Exception exception) when (exception is KubernetesException or OperationCanceledException or IOException or
                KeyNotFoundException or InvalidOperationException or FormatException)
            {
                if (!disposing)
                {
                    backend.Record("policy-watch-error", new { resourceName, reason = exception.Message });
                    Invalidate("resource watch lost");
                }
            }
        }
    }

    private async Task MonitorAsync()
    {
        try
        {
            while (!Token.IsCancellationRequested)
            {
                await Task.Delay(500, Token);
                await CheckAsync(Token);
            }
        }
        catch (Exception exception) when (exception is KubernetesException or OperationCanceledException or IOException)
        {
            if (!disposing)
                Invalidate("continuous policy/control proof failed");
        }
    }

    private void Invalidate(string reason)
    {
        if (Token.IsCancellationRequested)
            return;
        backend.Record("policy-invalidated", new { verifier, reason });
        lifetime.Cancel();
    }

    public async Task CheckAsync(CancellationToken cancellationToken)
    {
        if (Token.IsCancellationRequested)
            throw new KubernetesException("Kubernetes isolation proof is invalid", "Policy");
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, Token);
        await checks.WaitAsync(linked.Token);
        try
        {
            await ReconcileAsync(linked.Token);
            await ProbeAsync(backend, control.Resource.Name, ip, "connected", linked.Token);
            await ProbeAsync(backend, verifier.Name, ip, "denied", linked.Token);
            backend.Record("policy-control", new { verifier, control = "connected", verifierResult = "denied" });
        }
        catch (Exception exception) when (exception is KeyNotFoundException or InvalidOperationException or FormatException)
        {
            throw new KubernetesException("Kubernetes policy/identity proof metadata is malformed", "Policy");
        }
        finally { checks.Release(); }
    }

    private async Task ReconcileAsync(CancellationToken cancellationToken)
    {
        using JsonDocument policies = await transport.JsonAsync(ns, ["get", "networkpolicies", "-o", "json"],
            cancellationToken: cancellationToken);
        ValidatePolicies(policies.RootElement, policy, ns);
        foreach (KubernetesResource resource in new[] { namespaceResource, verifier })
        {
            using JsonDocument actual = await transport.JsonAsync(ns,
                ["get", resource.Kind.ToLowerInvariant(), resource.Name, "-o", "json"],
                cancellationToken: cancellationToken);
            if (actual.RootElement.GetProperty("metadata").GetProperty("uid").GetString() != resource.Uid ||
                actual.RootElement.GetProperty("metadata").TryGetProperty("deletionTimestamp", out _))
                throw new KubernetesException("namespace/verifier identity is no longer valid", "Policy");
        }
        if (Token.IsCancellationRequested)
            throw new KubernetesException("Kubernetes policy changed during reconciliation", "Policy");
    }

    internal static void ValidatePolicies(JsonElement list, KubernetesResource policy, string ns)
    {
        try { ValidatePoliciesCore(list, policy, ns); }
        catch (Exception exception) when (exception is KeyNotFoundException or InvalidOperationException or FormatException)
        {
            throw new KubernetesException("Kubernetes policy proof metadata is malformed", "Policy");
        }
    }

    private static void ValidatePoliciesCore(JsonElement list, KubernetesResource policy, string ns)
    {
        JsonElement[] items = list.GetProperty("items").EnumerateArray().ToArray();
        if (items.Length != 1 || items[0].GetProperty("metadata").GetProperty("uid").GetString() != policy.Uid ||
            items[0].GetProperty("metadata").GetProperty("name").GetString() != policy.Name)
            throw new KubernetesException("unexpected or replaced Kubernetes network policy", "Policy");
        JsonElement spec = items[0].GetProperty("spec");
        JsonElement selector = spec.GetProperty("podSelector");
        if (selector.TryGetProperty("matchExpressions", out _) ||
            selector.GetProperty("matchLabels").EnumerateObject().Count() != 2 ||
            selector.GetProperty("matchLabels").GetProperty("wharf.dev/owner").GetString() != ns ||
            selector.GetProperty("matchLabels").GetProperty("wharf.dev/role").GetString() != "verifier" ||
            spec.GetProperty("policyTypes").GetArrayLength() != 1 ||
            spec.GetProperty("policyTypes")[0].GetString() != "Egress" ||
            spec.TryGetProperty("egress", out JsonElement egress) && egress.GetArrayLength() != 0 ||
            spec.TryGetProperty("ingress", out _))
            throw new KubernetesException("Kubernetes deny-egress spec changed", "Policy");
    }

    private static async Task<string> ProbeValueAsync(KubernetesSmokeBackend backend, string pod, string ip,
        CancellationToken cancellationToken)
    {
        KubectlResult result = await backend.ExecAsync(pod, ["python3", "-c", KubernetesScripts.Probe, ip],
            cancellationToken);
        string actual = result.Text.Trim();
        if (actual is not ("connected" or "denied"))
            throw new KubernetesException("inconclusive Kubernetes network control", "Policy");
        return actual;
    }

    private static async Task ProbeAsync(KubernetesSmokeBackend backend, string pod, string ip, string expected,
        CancellationToken cancellationToken)
    {
        if (await ProbeValueAsync(backend, pod, ip, cancellationToken) != expected)
            throw new KubernetesException("Kubernetes network control failed", "Policy");
    }

    public ValueTask DisposeAsync() => CloseAsync(release: false);

    public async ValueTask CloseAsync(bool release)
    {
        disposing = true;
        lifetime.Cancel();
        await Task.WhenAll(watches);
        if (monitor is not null)
            await monitor;
        if (!release)
        {
            backend.Record("held-policy-proof-resources", new
            {
                verifier,
                policy,
                endpoint = endpoint.Resource,
                control = control.Resource
            });
            return;
        }
        policyLease.Retained = true;
        endpoint.Retained = true;
        control.Retained = true;
        await policyLease.DisposeAsync();
        await endpoint.DisposeAsync();
        await control.DisposeAsync();
    }
}
