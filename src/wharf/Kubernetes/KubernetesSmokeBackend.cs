using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Tomlyn;
using Tomlyn.Model;
using Wharf.Agent;
using Wharf.Configuration;
using Wharf.Copilot;
using Wharf.Image;
using Wharf.Run;
using Wharf.State;
using Wharf.Tasks;
using Wharf.Verifier;

namespace Wharf.Kubernetes;

internal sealed record KubernetesResource(string Kind, string Name, string Uid, string Role, string Identity);

internal sealed record KubernetesSmokeHooks(
    Func<KubernetesSmokeBackend, string, CancellationToken, Task>? AgentPrepared = null,
    Func<KubernetesSmokeBackend, string, CancellationToken, Task>? BeforeHiddenTransfer = null,
    Func<int, VerifierCommand, VerifierCommand>? VerifierCommand = null,
    Func<KubernetesSmokeBackend, string, CancellationToken, Task>? BeforeAgentRetention = null);

internal sealed class KubernetesResourceLease(
    KubernetesSmokeBackend backend, KubernetesResource resource, string? requiredResult = null) : IAsyncDisposable
{
    public KubernetesResource Resource { get; } = resource;
    public bool Retained { get; set; }
    public bool RemoteRetained { get; set; }
    public bool PublicationConfirmed { get; set; }
    public bool Deleted { get; private set; }
    public bool CanRelease => Retained || RemoteRetained && PublicationConfirmed &&
        requiredResult is not null && File.Exists(requiredResult);

    public async ValueTask DisposeAsync()
    {
        if (Deleted || !CanRelease)
            return;
        Deleted = await backend.DeleteOwnedAsync(Resource);
    }
}

internal sealed class KubernetesSmokeBackend :
    IAgentImagePreparer, IAgentWorkspacePreparer, IAgentRunner, IVerifierPreparation, IAsyncDisposable
{
    internal const string ParentImage = "public.ecr.aws/x8v8d7g8/mars-base:latest";
    private readonly KubectlTransport transport;
    private readonly ConcurrentDictionary<string, KubernetesResourceLease> agents = new(StringComparer.Ordinal);
    private readonly List<KubernetesResourceLease> leases = [];
    private readonly object evidenceLock = new();
    private string runDirectory = "";
    private string ns = "";
    private string node = "";
    private KubernetesResource? namespaceResource;
    private HarborTask? task;
    private RunConfiguration? configuration;
    private int verifierNumber;
    private bool cleanupFailed;
    internal KubernetesSmokeHooks? Hooks { get; init; }
    internal string NamespaceName => ns;
    internal IReadOnlyList<KubernetesResourceLease> OwnedLeases => leases;
    internal KubernetesResourceLease RegisterLease(KubernetesResource resource)
    {
        var lease = new KubernetesResourceLease(this, resource);
        leases.Add(lease);
        return lease;
    }
    public string Backend => "kubernetes";
    public string Context => transport.Context;
    internal bool FinalProof { get; private set; }

    public KubernetesSmokeBackend(string context, string executable = "kubectl") =>
        transport = new(context, executable);

    public void InitializeRun(string runDirectory, RunConfiguration configuration, IReadOnlyList<HarborTask> tasks)
    {
        this.runDirectory = runDirectory;
        this.configuration = configuration;
        if (tasks.Count != 1 || configuration.K != 1 || configuration.N != 1 || configuration.P != 1 ||
            configuration.Mounts.Count != 0)
            throw new RunException("Kubernetes smoke supports one fixture, K=N=P=1, without additional mounts");
        task = tasks[0];
        ValidateFixture(task);
        Record("backend", new
        {
            Context,
            preparation = "pod-local",
            parentImage = ParentImage,
            isolation = "experimental-tested-deny-egress",
            task.TaskId,
            task.SourceChecksum
        });
    }

    internal static void ValidateFixture(HarborTask task)
    {
        if (task.TaskId != "smoke-dotnet" || task.SchemaVersion != "1.3" || task.Language != "csharp" ||
            task.EnvironmentImage is not null || task.Gpus is not (null or 0))
            throw new RunException("Kubernetes smoke admits only the supported schema 1.3 C# smoke-dotnet fixture");
        foreach ((string file, string hash) in new[]
        {
            ("environment/Dockerfile", "30de10bcadc81a9428e16bdfe9fd56dceb6a7a61f02c2dad92ed8a6684a37edb"),
            ("tests/Dockerfile", "e9f2adabed9fb61f367c7db5daf2f38d0556b2110df981d5a6cc530ece54e54e")
        })
            if (!File.Exists(Path.Combine(task.RootPath, file)) ||
                Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(Path.Combine(task.RootPath, file)))) != hash)
                throw new RunException("Kubernetes smoke preparation Dockerfile does not match the admitted fixture");
        foreach (string root in new[] { "environment", "tests" })
        {
            if ((File.GetAttributes(Path.Combine(task.RootPath, root)) & FileAttributes.ReparsePoint) != 0 ||
                File.Exists(Path.Combine(task.RootPath, ".dockerignore")))
                throw new RunException("Kubernetes smoke rejects linked preparation roots and Dockerignore semantics");
            foreach (string entry in Directory.EnumerateFileSystemEntries(
                Path.Combine(task.RootPath, root), "*", SearchOption.AllDirectories))
                if ((File.GetAttributes(entry) & FileAttributes.ReparsePoint) != 0 ||
                    Path.GetFileName(entry) == ".git" ||
                    Path.GetFileName(entry).EndsWith(".dockerignore", StringComparison.OrdinalIgnoreCase))
                    throw new RunException("Kubernetes smoke rejects symlinks, preseeded Git and Dockerignore semantics");
        }
        foreach (string file in new[] { "environment/app/smoke-dotnet.csproj", "tests/app/smoke-dotnet.csproj",
            "tests/test.sh", "tests/grader.py", "tests/config.json", "tests/test.patch" })
            if (!File.Exists(Path.Combine(task.RootPath, file)))
                throw new RunException("Kubernetes smoke is missing a required preparation input");
        TomlTable manifest = Toml.ToModel(File.ReadAllText(Path.Combine(task.RootPath, "task.toml")));
        foreach (string section in new[] { "agent", "verifier", "environment", "solution" })
            if (manifest.TryGetValue(section, out object? value) && value is TomlTable table &&
                table.TryGetValue("env", out object? env) && env is TomlTable variables && variables.Count != 0)
                throw new RunException("Kubernetes smoke rejects task environment overrides");
        if (manifest["environment"] is not TomlTable environment ||
            environment.TryGetValue("mcp_servers", out object? servers) && servers is TomlArray { Count: > 0 } ||
            environment.ContainsKey("mounts") || manifest.ContainsKey("mounts"))
            throw new RunException("Kubernetes smoke rejects unsupported task mounts and MCP settings");
        ValidateSettings(manifest, "environment",
            ["build_timeout_sec", "os", "cpus", "memory_mb", "storage_mb", "gpus", "mcp_servers", "env"]);
        ValidateSettings(manifest, "agent", ["network_mode", "timeout_sec", "env"]);
        ValidateSettings(manifest, "verifier",
            ["network_mode", "environment_mode", "timeout_sec", "env", "environment"]);
        ValidateSettings(manifest, "solution", ["env"]);
        if (!manifest.TryGetValue("verifier", out object? verifierValue) || verifierValue is not TomlTable verifier ||
            !verifier.TryGetValue("network_mode", out object? networkMode) || networkMode as string != "no-network" ||
            !verifier.TryGetValue("environment_mode", out object? environmentMode) || environmentMode as string != "separate" ||
            !manifest.TryGetValue("artifacts", out object? artifactValue) ||
            artifactValue is not TomlArray artifacts || artifacts.Count != 1 ||
            artifacts[0] as string != "/logs/artifacts/model.patch")
            throw new RunException("Kubernetes smoke rejects unsupported verifier/artifact settings");
        ValidateSettings(verifier, "environment", ["build_timeout_sec", "cpus", "memory_mb", "storage_mb"]);
    }

    private static void ValidateSettings(TomlTable manifest, string section, string[] allowed)
    {
        if (manifest.TryGetValue(section, out object? value) && value is TomlTable table &&
            table.Keys.Any(key => !allowed.Contains(key, StringComparer.Ordinal)))
            throw new RunException("Kubernetes smoke rejects unsupported task execution settings");
    }

    public async Task<string> PrepareAsync(HarborTask task, string evidenceDirectory, string imageName,
        Action<string>? progress = null, CancellationToken cancellationToken = default, string? copilotVersion = null)
    {
        try
        {
            ValidateFixture(task);
            if (namespaceResource is null)
                await InitializeNamespaceAsync(cancellationToken);
            return ParentImage;
        }
        catch (KubernetesException exception) { throw AgentFailure(exception); }
        catch (Exception exception) when (exception is KeyNotFoundException or InvalidOperationException or FormatException)
        {
            throw new AgentExecutionException("Kubernetes admission metadata is malformed", "KubernetesAdmission");
        }
    }

    public Task RemoveImageAsync(string image, CancellationToken cancellationToken = default) => Task.CompletedTask;

    private async Task InitializeNamespaceAsync(CancellationToken cancellationToken)
    {
        using JsonDocument nodes = await transport.JsonAsync(null, ["get", "nodes", "-o", "json"],
            cancellationToken: cancellationToken);
        JsonElement[] items = nodes.RootElement.GetProperty("items").EnumerateArray().ToArray();
        if (items.Length != 1)
            throw new KubernetesException("Kubernetes smoke requires exactly one node", "Admission");
        JsonElement selected = items[0];
        JsonElement status = selected.GetProperty("status");
        JsonElement info = status.GetProperty("nodeInfo");
        if (info.GetProperty("operatingSystem").GetString() != "linux" ||
            info.GetProperty("architecture").GetString() != "amd64" ||
            selected.GetProperty("spec").TryGetProperty("unschedulable", out JsonElement unschedulable) &&
            unschedulable.GetBoolean() ||
            !status.GetProperty("conditions").EnumerateArray().Any(condition =>
                condition.GetProperty("type").GetString() == "Ready" &&
                condition.GetProperty("status").GetString() == "True"))
            throw new KubernetesException("Kubernetes smoke requires a Ready schedulable Linux amd64 node", "Admission");
        string memory = status.GetProperty("allocatable").GetProperty("memory").GetString()!;
        if (!memory.EndsWith("Ki", StringComparison.Ordinal) || !long.TryParse(memory[..^2], out long ki) ||
            ki < 16 * 1024 * 1024)
            throw new KubernetesException("Kubernetes node allocatable memory is insufficient or unsupported", "Admission");
        node = selected.GetProperty("metadata").GetProperty("name").GetString()!;
        using JsonDocument configz = await transport.JsonAsync(null,
            ["get", "--raw", $"/api/v1/nodes/{node}/proxy/configz"], cancellationToken: cancellationToken);
        int podPidsLimit = configz.RootElement.GetProperty("kubeletconfig").GetProperty("podPidsLimit").GetInt32();
        if (podPidsLimit != 1024)
            throw new KubernetesException("Kubernetes smoke requires verified podPidsLimit=1024", "Admission");
        Record("node", new
        {
            node,
            uid = selected.GetProperty("metadata").GetProperty("uid").GetString(),
            nodeInfo = info,
            allocatableMemory = memory,
            addresses = status.GetProperty("addresses")
        });
        Record("configz", new { node, podPidsLimit, source = $"/api/v1/nodes/{node}/proxy/configz" });
        foreach ((string resource, string[] verbs) in new[]
        {
            ("namespaces", new[] { "create", "get", "delete", "watch" }),
            ("pods", new[] { "create", "get", "list", "delete", "watch" }),
            ("pods/exec", new[] { "create" }),
            ("networkpolicies.networking.k8s.io", new[] { "create", "get", "list", "delete", "watch" }),
            ("nodes/proxy", new[] { "get" })
        })
            foreach (string verb in verbs)
            {
                KubectlResult permission = await transport.RunAsync(null,
                    ["auth", "can-i", verb, resource], cancellationToken: cancellationToken);
                if (permission.ExitCode != 0 || permission.Text.Trim() != "yes")
                    throw new KubernetesException($"Kubernetes permission missing: {verb} {resource}", "Admission");
            }
        ns = "wharf-smoke-" + Guid.NewGuid().ToString("N")[..16];
        Record("namespace-request", new { name = ns });
        using JsonDocument created = await transport.JsonAsync(null, ["create", "-f", "-", "-o", "json"],
            new
            {
                apiVersion = "v1",
                kind = "Namespace",
                metadata = new
                {
                    name = ns,
                    labels = new Dictionary<string, string> { ["wharf.dev/owner"] = ns }
                }
            }, cancellationToken);
        namespaceResource = Resource(created.RootElement, "Namespace", "invocation", ns);
        Record("resource", namespaceResource);
    }

    internal static object PodManifest(string ns, string name, string role, string node, string command) => new
    {
        apiVersion = "v1",
        kind = "Pod",
        metadata = new
        {
            name,
            @namespace = ns,
            labels = new Dictionary<string, string>
            {
                ["wharf.dev/owner"] = ns,
                ["wharf.dev/role"] = role
            }
        },
        spec = new
        {
            restartPolicy = "Never",
            automountServiceAccountToken = false,
            nodeName = node,
            hostNetwork = false,
            hostPID = false,
            hostIPC = false,
            containers = new[] { new
            {
                name = "worker", image = ParentImage, imagePullPolicy = "IfNotPresent",
                command = new[] { "python3", "-u", "-c", command },
                resources = new { limits = new { memory = "8Gi" }, requests = new { memory = "512Mi" } },
                securityContext = new
                {
                    runAsUser = 0, runAsGroup = 0, privileged = false,
                    allowPrivilegeEscalation = false,
                    capabilities = new { drop = new[] { "ALL" },
                        add = new[] { "CHOWN", "DAC_OVERRIDE", "FOWNER", "SETUID", "SETGID", "SETPCAP", "KILL" } },
                    seccompProfile = new { type = "RuntimeDefault" }
                }
            } }
        }
    };

    internal async Task<KubernetesResourceLease> CreatePodAsync(string name, string role, string identity,
        string command, string? resultPath, CancellationToken cancellationToken)
    {
        using JsonDocument created = await transport.JsonAsync(ns, ["create", "-f", "-", "-o", "json"],
            PodManifest(ns, name, role, node, command), cancellationToken);
        KubernetesResource resource = Resource(created.RootElement, "Pod", role, identity);
        Record("resource", resource);
        var lease = new KubernetesResourceLease(this, resource, resultPath);
        leases.Add(lease);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromMinutes(5));
        while (true)
        {
            using JsonDocument pod = await transport.JsonAsync(ns, ["get", "pod", name, "-o", "json"],
                cancellationToken: deadline.Token);
            JsonElement root = pod.RootElement;
            if (root.GetProperty("metadata").GetProperty("uid").GetString() != resource.Uid ||
                root.GetProperty("spec").GetProperty("nodeName").GetString() != node)
                throw new KubernetesException("owned pod identity or placement changed", "Admission");
            if (root.GetProperty("status").TryGetProperty("containerStatuses", out JsonElement containers) &&
                containers.GetArrayLength() == 1 && containers.EnumerateArray().All(container =>
                    container.GetProperty("ready").GetBoolean() &&
                    container.GetProperty("restartCount").GetInt32() == 0 &&
                    !string.IsNullOrWhiteSpace(container.GetProperty("imageID").GetString())))
            {
                ValidatePodAdmission(root);
                JsonElement admitted = root.GetProperty("spec").GetProperty("containers")[0];
                Record("pod-ready", new
                {
                    pod = resource,
                    node,
                    image = admitted.GetProperty("image").GetString(),
                    imageId = containers[0].GetProperty("imageID").GetString(),
                    restartCount = containers[0].GetProperty("restartCount").GetInt32(),
                    securityContext = admitted.GetProperty("securityContext"),
                    resources = admitted.GetProperty("resources")
                });
                return lease;
            }
            string? phase = root.GetProperty("status").TryGetProperty("phase", out JsonElement phaseValue)
                ? phaseValue.GetString() : null;
            if (phase is "Failed" or "Succeeded")
                throw new KubernetesException("Kubernetes pod terminated during admission", "Admission");
            await Task.Delay(500, deadline.Token);
        }
    }

    internal static void ValidatePodAdmission(JsonElement pod)
    {
        try { ValidatePodAdmissionCore(pod); }
        catch (Exception exception) when (exception is KeyNotFoundException or InvalidOperationException or FormatException)
        {
            throw new KubernetesException("pod admission metadata is malformed", "Admission");
        }
    }

    private static void ValidatePodAdmissionCore(JsonElement pod)
    {
        JsonElement spec = pod.GetProperty("spec");
        foreach (string name in new[] { "hostNetwork", "hostPID", "hostIPC" })
            if (spec.TryGetProperty(name, out JsonElement value) && value.GetBoolean())
                throw new KubernetesException("pod admission enabled a forbidden host namespace", "Admission");
        if (spec.GetProperty("restartPolicy").GetString() != "Never" ||
            spec.GetProperty("automountServiceAccountToken").GetBoolean() ||
            spec.GetProperty("containers").GetArrayLength() != 1 ||
            new[] { "initContainers", "ephemeralContainers" }.Any(name =>
                spec.TryGetProperty(name, out JsonElement extra) && extra.GetArrayLength() != 0) ||
            spec.TryGetProperty("volumes", out JsonElement volumes) && volumes.GetArrayLength() != 0)
            throw new KubernetesException("pod admission changed lifecycle, mounts or container count", "Admission");
        JsonElement container = spec.GetProperty("containers")[0];
        JsonElement security = container.GetProperty("securityContext");
        string[] allowed = ["CHOWN", "DAC_OVERRIDE", "FOWNER", "SETUID", "SETGID", "SETPCAP", "KILL"];
        string[] actual = security.GetProperty("capabilities").GetProperty("add").EnumerateArray()
            .Select(value => value.GetString()!).ToArray();
        if (container.GetProperty("image").GetString() != ParentImage ||
            container.GetProperty("resources").GetProperty("limits").GetProperty("memory").GetString() != "8Gi" ||
            security.GetProperty("privileged").GetBoolean() ||
            security.GetProperty("allowPrivilegeEscalation").GetBoolean() ||
            security.GetProperty("runAsUser").GetInt32() != 0 ||
            security.GetProperty("runAsGroup").GetInt32() != 0 ||
            security.GetProperty("seccompProfile").GetProperty("type").GetString() != "RuntimeDefault" ||
            !actual.Order(StringComparer.Ordinal).SequenceEqual(allowed.Order(StringComparer.Ordinal)) ||
            security.GetProperty("capabilities").GetProperty("drop").GetArrayLength() != 1 ||
            security.GetProperty("capabilities").GetProperty("drop")[0].GetString() != "ALL")
            throw new KubernetesException("pod admission changed the trusted preparation security/resource contract", "Admission");
    }

    private static KubernetesResource Resource(JsonElement json, string kind, string role, string identity) =>
        new(kind, json.GetProperty("metadata").GetProperty("name").GetString()!,
            json.GetProperty("metadata").GetProperty("uid").GetString()!, role, identity);

    public async Task PrepareAsync(AgentExecutionRequest request, CancellationToken cancellationToken)
    {
        CancellationToken caller = cancellationToken;
        using var setup = CancellationTokenSource.CreateLinkedTokenSource(caller);
        setup.CancelAfter(TimeSpan.FromSeconds(RunService.ResolveTimeoutSeconds(
            configuration!.Timeouts.SetupSeconds, task!.AgentBuildTimeoutSeconds, 1800)));
        cancellationToken = setup.Token;
        try
        {
            if (request.TaskId != task!.TaskId || request.AgentImage != ParentImage ||
                request.Invocation.RequestedVersion != request.Invocation.EffectiveVersion ||
                request.Invocation.ReadsCredentialFromStdin)
                throw new KubernetesException("unsupported agent fixture, image, CLI version or stdin credential mode", "Admission");
            string evidence = Path.Combine(Path.GetDirectoryName(request.WorkspaceDirectory)!, "agent");
            KubernetesResourceLease lease = await CreatePodAsync(
                $"agent-{Guid.NewGuid():N}"[..25], "agent", request.ContainerName!, KubernetesScripts.Reaper,
                Path.Combine(evidence, "result.json"), cancellationToken);
            agents[request.ContainerName!] = lease;
            await PreparePodAsync(lease.Resource.Name, Path.Combine(task!.RootPath, "environment", "app"),
                evidence, cancellationToken);
            await InstallAndProbeCliAsync(lease.Resource.Name, request.Invocation.Cli,
                request.Invocation.EffectiveVersion, cancellationToken);
            if (Hooks?.AgentPrepared is { } prepared)
                await prepared(this, lease.Resource.Name, cancellationToken);
        }
        catch (KubernetesException exception) { throw AgentFailure(exception); }
        catch (OperationCanceledException) when (!caller.IsCancellationRequested)
        {
            throw new AgentExecutionException("Kubernetes agent preparation exceeded its deadline", "KubernetesAdmission");
        }
        catch (Exception exception) when (exception is KeyNotFoundException or InvalidOperationException or FormatException)
        {
            throw new AgentExecutionException("Kubernetes pod preparation metadata is malformed", "KubernetesAdmission");
        }
    }

    internal async Task InstallAndProbeCliAsync(string pod, string name, string selectedVersion,
            CancellationToken cancellationToken)
    {
        AgentCli cli = AgentCli.For(name);
        string exact = CopilotAdapter.NormalizeVersion(selectedVersion, name);
        KubectlResult installed = await transport.RunAsync(ns,
            ["exec", pod, "--", "/bin/bash", "-lc",
                 $"npm install --prefix {cli.InstallPath} {cli.Package}@{exact} --no-audit --no-fund"],
            cancellationToken: cancellationToken, timeout: TimeSpan.FromMinutes(5));
        Record("cli-install", new
        {
            pod,
            cli.Name,
            exact,
            installed.ExitCode,
            output = installed.Text,
            error = installed.Error
        });
        KubectlTransport.RequireSuccess(installed);
        string packageFile = $"{cli.InstallPath}/node_modules/{cli.Package}/package.json";
        KubectlResult package = await ExecAsync(pod, ["node", "-p", $"require('{packageFile}').version"], cancellationToken);
        KubectlResult version = await transport.RunAsync(ns,
            new[] { "exec", pod, "--" }.Concat(UserCommand(
                [$"{cli.InstallPath}/node_modules/.bin/{cli.Name}", "--version"])).ToArray(),
            cancellationToken: cancellationToken);
        Record("cli-version-probe", new
        {
            pod,
            cli.Name,
            exact,
            version.ExitCode,
            output = version.Text,
            error = version.Error
        });
        KubectlTransport.RequireSuccess(version);
        string effective = ParseCliVersion(cli.Name, version.Text);
        if (package.Text.Trim() != exact || effective != exact)
            throw new KubernetesException("installed CLI does not match exact selected version", "Admission");
        Record("cli", new
        {
            pod,
            cli.Name,
            cli.Package,
            requestedVersion = exact,
            effectiveVersion = effective,
            packageVersion = package.Text.Trim()
        });
    }
    internal static string ParseCliVersion(string cli, string output)
    {
        string first = output.Split('\n')[0].Trim();
        string version = cli switch
        {
            "copilot" when first.StartsWith("GitHub Copilot CLI ", StringComparison.Ordinal) =>
                first["GitHub Copilot CLI ".Length..].TrimEnd('.'),
            "claude" when first.EndsWith(" (Claude Code)", StringComparison.Ordinal) =>
                first[..^" (Claude Code)".Length],
            "codex" when first.StartsWith("codex-cli ", StringComparison.Ordinal) =>
                first["codex-cli ".Length..],
            _ => throw new KubernetesException("CLI version probe has an unrecognized provider format", "Admission")
        };
        try { return CopilotAdapter.NormalizeVersion(version, cli); }
        catch (CopilotAdapterException)
        {
            throw new KubernetesException("CLI version probe is not an exact three-part version", "Admission");
        }
    }
    private async Task PreparePodAsync(string pod, string source, string evidence, CancellationToken cancellationToken)
    {
        KubectlResult bootstrap = await transport.RunAsync(ns,
            ["exec", pod, "--", "/bin/bash", "-lc", KubernetesScripts.Bootstrap],
            cancellationToken: cancellationToken, timeout: TimeSpan.FromMinutes(15));
        Directory.CreateDirectory(evidence);
        AtomicFile.Replace(Path.Combine(evidence, $"bootstrap-{pod}.log"), bootstrap.Text + bootstrap.Error);
        KubectlTransport.RequireSuccess(bootstrap);
        await transport.SendDirectoryAsync(ns, pod, source, "/app", cancellationToken);
        await ShellAsync(pod, KubernetesScripts.InitializeGit, cancellationToken, TimeSpan.FromMinutes(5));
        await WriteRemoteAsync(pod, "/opt/wharf/run.py", Encoding.UTF8.GetBytes(KubernetesScripts.Launcher), cancellationToken);
        await WriteRemoteAsync(pod, "/opt/wharf/stop.py", Encoding.UTF8.GetBytes(KubernetesScripts.Stop), cancellationToken);
        KubectlResult identity = await UserAsync(pod, ["python3", "-c", KubernetesScripts.Identity], cancellationToken);
        Record("command-identity", new { pod, identity = identity.Text.Trim() });
        KubectlResult baseline = await UserAsync(pod, ["git", "-C", "/app", "rev-parse", "HEAD"], cancellationToken);
        KubectlResult sdk = await UserAsync(pod, ["dotnet", "--version"], cancellationToken);
        Record("pristine-source", new { pod, source, initialCommit = baseline.Text.Trim(), sdkVersion = sdk.Text.Trim() });
        KubectlResult cgroup = await ExecAsync(pod, ["cat", "/sys/fs/cgroup/pids.max"], cancellationToken);
        Record("container-cgroup", new
        {
            pod,
            childPidsMax = cgroup.Text.Trim(),
            scope = "container namespace; parent pod policy verified separately via configz"
        });
    }

    public Task PrepareForHostCleanupAsync(AgentExecutionRequest request, CancellationToken cancellationToken) =>
        Task.CompletedTask;

    public void EvidencePublished(AgentExecutionRequest request, AgentEvidenceSummary summary)
    {
        KubernetesResourceLease lease = agents[request.ContainerName!];
        Record("agent-evidence-published", new { resource = lease.Resource, summary.Status });
        lease.PublicationConfirmed = true;
    }

    public async Task<AgentRunResult> RunAsync(AgentExecutionRequest request, CancellationToken cancellationToken)
    {
        KubernetesResourceLease lease = agents[request.ContainerName!];
        string pod = lease.Resource.Name;
        string evidence = request.EvidenceDirectory!;
        string? baseCommit = null;
        try
        {
            await using KubernetesIdentityWatch watch = await KubernetesIdentityWatch.StartAsync(
                transport, this, ns, namespaceResource!, lease.Resource, cancellationToken,
                (request.Timeout ?? TimeSpan.FromMinutes(90)) + TimeSpan.FromMinutes(5));
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, watch.Token);
            KubectlResult head = await UserAsync(pod, ["git", "-C", "/workspace", "rev-parse", "HEAD"], cancellationToken);
            baseCommit = head.Text.Trim();
            Record("agent-baseline", new { pod = lease.Resource, baseCommit });
            long beforeOom = await ReadOomKillsAsync(pod, cancellationToken);
            Dictionary<string, string> env = LaunchEnvironment(request.Invocation);
            JsonElement command = await RunRemoteAsync(pod,
                new[] { request.Invocation.Executable }.Concat(request.Invocation.Arguments).ToArray(),
                env, AgentCli.For(request.Invocation.Cli).InstallPath + "/node_modules/.bin",
                "/workspace", "/logs/agent", request.Invocation.Cli,
                request.Timeout ?? TimeSpan.FromMinutes(90), linked.Token);
            long afterOom = await ReadOomKillsAsync(pod, CancellationToken.None);
            Record("agent-memory-events", new { pod = lease.Resource, beforeOomKills = beforeOom, afterOomKills = afterOom });
            await CapturePatchAsync(pod, baseCommit, CancellationToken.None);
            if (Hooks?.BeforeAgentRetention is { } beforeRetention)
                await beforeRetention(this, pod, CancellationToken.None);
            await transport.ReceiveAsync(ns, pod, "/logs/agent", evidence,
                ["stdout.log", "stderr.log", "trajectory.jsonl", "patch.diff", "command.json"], CancellationToken.None);
            if (request.RetainWorkspace)
                await transport.ReceiveAsync(ns, pod, "/workspace", request.WorkspaceDirectory,
                    ["src/Hello.cs", "smoke-dotnet.csproj"], CancellationToken.None);
            string stdout = File.ReadAllText(Path.Combine(evidence, "stdout.log"));
            string stderr = File.ReadAllText(Path.Combine(evidence, "stderr.log"));
            string patch = File.ReadAllText(Path.Combine(evidence, "patch.diff"));
            Record("agent-retention", new
            {
                pod = lease.Resource,
                patchSha256 = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(Path.Combine(evidence, "patch.diff"))))
            });
            watch.RequireValid();
            lease.RemoteRetained = true;
            AgentUsage? usage = null;
            int? steps = null;
            int exitCode = command.GetProperty("exitCode").GetInt32();
            if (request.Invocation.Cli is "claude" or "codex")
            {
                try
                {
                    AgentStreamResult? parsed = request.Invocation.Cli == "claude"
                        ? ClaudeUsageParser.Parse(stdout) : CodexUsageParser.Parse(stdout);
                    usage = parsed?.Usage;
                    steps = parsed?.Turns;
                    if (parsed is null || parsed.IsError)
                        exitCode = exitCode == 0 ? 1 : exitCode;
                }
                catch (AgentExecutionException exception)
                {
                    exitCode = exitCode == 0 ? 1 : exitCode;
                    stderr += $"\n{exception.Message}";
                }
            }
            else
                usage = DockerAgentRunner.CopilotUsageParser.Parse(stderr, Path.Combine(evidence, "copilot-logs"));
            cancellationToken.ThrowIfCancellationRequested();
            return new AgentRunResult(exitCode, stdout, stderr, stdout, patch,
                TimeSpan.FromMilliseconds(command.GetProperty("durationMilliseconds").GetInt64()),
                Tokens: usage is null ? null : checked((int)usage.TotalTokens), Steps: steps,
                Requests: usage?.Requests, Cost: usage?.AiCredits, Usage: usage,
                OutOfMemory: afterOom > beforeOom,
                TimedOut: command.GetProperty("timedOut").GetBoolean());
        }
        catch (KubernetesException exception)
        {
            if (baseCommit is not null && exception.Kind != "Retention")
            {
                try
                {
                    await ExecAsync(pod, ["python3", "/opt/wharf/stop.py"], CancellationToken.None);
                    await CapturePatchAsync(pod, baseCommit, CancellationToken.None);
                    await transport.ReceiveAsync(ns, pod, "/logs/agent", Path.Combine(evidence, "partial-recovery"),
                        ["stdout.log", "stderr.log", "trajectory.jsonl", "patch.diff"], CancellationToken.None);
                    Record("partial-agent-recovery", new { resource = lease.Resource, primaryFailure = exception.Kind });
                }
                catch (Exception secondary) when (secondary is KubernetesException or IOException)
                {
                    Record("partial-agent-recovery-failed", new
                    {
                        resource = lease.Resource,
                        primaryFailure = exception.Kind,
                        requiredEvidenceStillHeld = true
                    });
                }
            }
            Record("held-evidence", new { resource = lease.Resource, reason = exception.Kind });
            throw AgentFailure(exception);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            Record("held-evidence", new { resource = lease.Resource, reason = "owned resource/controller watch lost" });
            throw new AgentExecutionException("Kubernetes owned resource/controller watch was lost", "KubernetesTransport");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Record("held-evidence", new { resource = lease.Resource, reason = "required local publication failed" });
            throw new AgentExecutionException("Kubernetes required evidence publication failed", "KubernetesRetention");
        }
    }

    internal static Dictionary<string, string> LaunchEnvironment(CopilotInvocation invocation)
    {
        if (invocation.ReadsCredentialFromStdin)
            throw new KubernetesException("stdin provider credentials are unsupported in Kubernetes smoke", "Admission");
        var environment = invocation.Environment.Where(pair => !pair.Key.StartsWith("WHARF_", StringComparison.Ordinal))
            .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
        if (invocation.Environment.TryGetValue("WHARF_COPILOT_CREDENTIAL_VARIABLE", out string? variable))
        {
            if (!DockerAgentRunner.IsEnvironmentVariable(variable))
                throw new KubernetesException("invalid credential variable", "Admission");
            string? value = invocation.CredentialValue ?? Environment.GetEnvironmentVariable(variable);
            if (value is not null)
                environment[variable] = value;
        }
        return environment;
    }

    private async Task CapturePatchAsync(string pod, string baseCommit, CancellationToken cancellationToken)
    {
        try
        {
            await ExecAsync(pod, ["python3", "-c",
                """
                import os,stat
                root='/logs/agent'
                assert os.path.realpath(root)==root
                for name in ('stdout.log','stderr.log'):
                    path=root+'/'+name
                    assert stat.S_ISREG(os.lstat(path).st_mode)
                    os.chown(path,1000,1000,follow_symlinks=False)
                """], cancellationToken);
        }
        catch (KubernetesException)
        {
            throw new KubernetesException("required original agent output is missing or unsafe", "Retention");
        }
        await UserAsync(pod, DockerAgentRunner.BuildPatchCaptureArguments(pod, baseCommit)
            .Skip(4).ToArray(), cancellationToken);
    }

    private async Task<long> ReadOomKillsAsync(string pod, CancellationToken cancellationToken)
    {
        KubectlResult counters = await ExecAsync(pod, ["cat", "/sys/fs/cgroup/memory.events"], cancellationToken);
        string[] fields = counters.Text.Split('\n').Single(line => line.StartsWith("oom_kill ", StringComparison.Ordinal))
            .Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (fields.Length != 2 || !long.TryParse(fields[1], out long value) || value < 0)
            throw new KubernetesException("pod OOM counter could not be validated");
        return value;
    }

    internal async Task<JsonElement> RunRemoteAsync(string pod, IReadOnlyList<string> arguments,
        Dictionary<string, string> environment, string path, string cwd, string logs, string cli,
        TimeSpan timeout, CancellationToken cancellationToken)
    {
        byte[] payload = JsonSerializer.SerializeToUtf8Bytes(new
        {
            arguments,
            environment,
            path,
            cwd,
            logs,
            cli,
            timeout = timeout.TotalSeconds
        });
        try
        {
            await ExecAsync(pod, ["rm", "-f", "/opt/wharf/control/command.json",
                "/opt/wharf/control/stop"], cancellationToken);
            KubectlTransport.RequireSuccess(await transport.RunAsync(ns,
                ["exec", "-i", pod, "--", "python3", "/opt/wharf/run.py"], payload, cancellationToken));
            using var deadline = new CancellationTokenSource(timeout + TimeSpan.FromSeconds(30));
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                JsonElement command = await ReadRemoteCommandAsync(pod, deadline.Token);
                if (!command.TryGetProperty("pending", out _))
                {
                    await ExecAsync(pod, ["python3", "/opt/wharf/stop.py"], CancellationToken.None);
                    await ExecAsync(pod, ["cp", "--remove-destination", "/opt/wharf/control/command.json", logs + "/command.json"],
                        CancellationToken.None);
                    return command;
                }
                await Task.Delay(250, deadline.Token);
            }
        }
        catch (Exception exception)
        {
            try
            {
                await ShellAsync(pod, "touch /opt/wharf/control/stop", CancellationToken.None);
                await ExecAsync(pod, ["python3", "/opt/wharf/stop.py"], CancellationToken.None);
                Record("remote-stop", new { pod, status = "stopped" });
            }
            catch { Record("remote-stop", new { pod, status = "unreachable; remote deadline remains active" }); }
            if (exception is OperationCanceledException && cancellationToken.IsCancellationRequested)
            {
                for (int i = 0; i < 40; i++)
                {
                    JsonElement command = await ReadRemoteCommandAsync(pod, CancellationToken.None);
                    if (!command.TryGetProperty("pending", out _))
                    {
                        await ExecAsync(pod, ["cp", "--remove-destination", "/opt/wharf/control/command.json", logs + "/command.json"],
                            CancellationToken.None);
                        return command;
                    }
                    await Task.Delay(250);
                }
            }
            if (exception is JsonException or InvalidOperationException or KeyNotFoundException ||
                exception is OperationCanceledException && !cancellationToken.IsCancellationRequested)
                throw new KubernetesException("remote command result/deadline could not be validated");
            throw;
        }
        finally { Array.Clear(payload); }
    }

    private async Task<JsonElement> ReadRemoteCommandAsync(string pod, CancellationToken cancellationToken)
    {
        KubectlResult result = await ExecAsync(pod, ["python3", "-c",
            """
            import os
            path='/opt/wharf/control/command.json'
            print(open(path).read() if os.path.exists(path) else '{"pending":true}')
            """], cancellationToken);
        try
        {
            using JsonDocument command = JsonDocument.Parse(result.Output);
            JsonElement value = command.RootElement;
            if (value.TryGetProperty("pending", out JsonElement pending))
            {
                if (pending.ValueKind != JsonValueKind.True || value.EnumerateObject().Count() != 1)
                    throw new KubernetesException("remote pending state is malformed");
            }
            else if (!value.TryGetProperty("exitCode", out JsonElement code) || !code.TryGetInt32(out _) ||
                !value.TryGetProperty("durationMilliseconds", out JsonElement duration) ||
                !duration.TryGetInt64(out long milliseconds) || milliseconds < 0 ||
                !value.TryGetProperty("timedOut", out JsonElement timedOut) ||
                timedOut.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                throw new KubernetesException("remote terminal state is malformed");
            return command.RootElement.Clone();
        }
        catch (JsonException) { throw new KubernetesException("remote command state is malformed"); }
    }

    public async Task<VerifierPreparation> PrepareAsync(VerifierPreparationRequest request, CancellationToken cancellationToken)
    {
        CancellationToken caller = cancellationToken;
        using var setup = CancellationTokenSource.CreateLinkedTokenSource(caller);
        setup.CancelAfter(TimeSpan.FromSeconds(RunService.ResolveTimeoutSeconds(
            configuration!.Timeouts.SetupSeconds, request.Task.VerifierBuildTimeoutSeconds, 1800)));
        cancellationToken = setup.Token;
        KubernetesPolicyProof? activeProof = null;
        bool handedOff = false;
        try
        {
            FinalProof = false;
            string name = $"verifier-{Guid.NewGuid():N}"[..25];
            KubernetesResourceLease lease = await CreatePodAsync(name, "verifier",
                $"{request.Task.TaskId}:verifier-retry-{request.Retry}:{++verifierNumber}",
                KubernetesScripts.Reaper, Path.Combine(request.EvidenceDirectory, "trial-result.json"), cancellationToken);
            await PreparePodAsync(name, Path.Combine(request.Task.RootPath, "tests", "app"),
                request.EvidenceDirectory, cancellationToken);
            await ExecAsync(name, ["dotnet", "build-server", "shutdown"], cancellationToken);
            KubectlResult preparationClosed = await ExecAsync(name, ["python3", "-c",
                """
                import os
                unexpected=[]
                for name in os.listdir('/proc'):
                    if not name.isdigit() or int(name) in (1,os.getpid()): continue
                    try:
                        text=open('/proc/'+name+'/status').read()
                        if not any(x.startswith('State:') and x.split()[1]=='Z' for x in text.splitlines()): unexpected.append(name)
                    except FileNotFoundError: pass
                assert not unexpected, 'preparation processes still active'
                for path in ('/proc/net/tcp','/proc/net/tcp6'):
                    assert not any(line.split()[3]=='01' for line in open(path).readlines()[1:]), 'preparation TCP connection still active'
                print('preparation closed; no active processes/connections')
                """], cancellationToken);
            Record("verifier-preparation-closed", new { pod = lease.Resource, result = preparationClosed.Text.Trim() });
            KubernetesPolicyProof proof = await KubernetesPolicyProof.CreateAsync(this, transport, ns,
                namespaceResource!, lease.Resource, cancellationToken, request.Timeout + TimeSpan.FromMinutes(5));
            activeProof = proof;
            using var transferCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, proof.Token);
            if (Hooks?.BeforeHiddenTransfer is { } beforeTransfer)
                await beforeTransfer(this, name, cancellationToken);
            await proof.CheckAsync(cancellationToken);
            Record("hidden-transfer-admitted", new { pod = lease.Resource });
            // Only the verifier receives hidden inputs; agent home and source tree never cross this boundary.
            foreach (string file in new[] { "test.sh", "grader.py", "config.json", "test.patch" })
                await WriteRemoteAsync(name, "/tests/" + file,
                    File.ReadAllBytes(Path.Combine(request.Task.RootPath, "tests", file)), transferCancellation.Token);
            await WriteRemoteAsync(name, "/logs/artifacts/model.patch", Encoding.UTF8.GetBytes(request.Patch), transferCancellation.Token);
            await ShellAsync(name,
                "chmod +x /tests/test.sh; chown -R 1000:1000 /tests /logs /app /home/wharf; " +
                "chown 0:0 /logs /logs/verifier; chmod 1777 /logs /logs/verifier",
                transferCancellation.Token);
            await proof.CheckAsync(cancellationToken);
            var service = new PristineVerifierService(new FilePristineWorkspaceFactory(),
                new RetainingPatchApplier(), new KubernetesVerifierRunner(this, lease, proof, request.Retry),
                _ => lease.PublicationConfirmed = true);
            var verifierRequest = new VerifierRequest(request.Task.TaskId,
                RunService.ResolveVerifierSource(request.Task), request.AgentWorkspaceDirectory,
                "experimental-tested-deny-egress", [new("grader", "/tests/test.sh", request.Timeout)],
                [], [], EvidenceDirectory: request.EvidenceDirectory, ArtifactsDirectory: request.ArtifactsDirectory);
            PreparedVerifierRun prepared = await service.PrepareAsync(verifierRequest, request.Patch,
                request.EvidenceDirectory, cancellationToken);
            handedOff = true;
            return new(service, prepared, new VerifierLease(this, lease, proof));
        }
        catch (KubernetesException exception)
        {
            throw new VerifierExecutionException(exception.Message, "VerifierKubernetes" + exception.Kind);
        }
        catch (Exception exception) when (exception is KeyNotFoundException or InvalidOperationException or FormatException)
        {
            throw new VerifierExecutionException("Kubernetes verifier preparation metadata is malformed",
                activeProof is null ? "VerifierKubernetesAdmission" : "VerifierKubernetesPolicy");
        }
        catch (OperationCanceledException) when (!caller.IsCancellationRequested)
        {
            throw new VerifierExecutionException(
                activeProof?.Token.IsCancellationRequested == true
                    ? "Kubernetes verifier policy proof was invalidated before execution"
                    : "Kubernetes verifier preparation exceeded its deadline",
                activeProof?.Token.IsCancellationRequested == true
                    ? "VerifierKubernetesPolicy" : "VerifierKubernetesAdmission");
        }
        finally
        {
            if (!handedOff && activeProof is not null)
                await activeProof.DisposeAsync();
        }
    }

    private sealed class VerifierLease(KubernetesSmokeBackend backend,
        KubernetesResourceLease pod, KubernetesPolicyProof proof) : IVerifierAcceptanceLease
    {
        public async Task AcceptAsync(CancellationToken cancellationToken)
        {
            try
            {
                await proof.CheckAsync(cancellationToken);
                backend.FinalProof = true;
                backend.Record("final-policy-proof", new { pod = pod.Resource, valid = true });
            }
            catch (KubernetesException exception)
            {
                backend.FinalProof = false;
                pod.RemoteRetained = false;
                throw new VerifierExecutionException(exception.Message, "VerifierKubernetesPolicy");
            }
            catch (OperationCanceledException) when (proof.Token.IsCancellationRequested &&
                !cancellationToken.IsCancellationRequested)
            {
                backend.FinalProof = false;
                pod.RemoteRetained = false;
                throw new VerifierExecutionException("Kubernetes final isolation proof was invalidated",
                    "VerifierKubernetesPolicy");
            }
        }

        public async ValueTask DisposeAsync()
        {
            if (proof.Token.IsCancellationRequested)
                backend.FinalProof = false;
            await proof.CloseAsync(pod.CanRelease);
            await pod.DisposeAsync();
        }
    }

    private sealed class KubernetesVerifierRunner(
        KubernetesSmokeBackend backend, KubernetesResourceLease lease, KubernetesPolicyProof proof, int retry) : IVerifierRunner
    {
        public async Task<VerifierCommandResult> RunAsync(VerifierRequest request, string workspaceDirectory,
            VerifierCommand command, CancellationToken cancellationToken)
        {
            string pod = lease.Resource.Name;
            try
            {
                command = backend.Hooks?.VerifierCommand?.Invoke(retry, command) ?? command;
                await proof.CheckAsync(cancellationToken);
                using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, proof.Token);
                JsonElement result = await backend.RunRemoteAsync(pod, ["/bin/bash", "-lc", command.Command],
                    [], "/usr/bin", "/app", "/logs/verifier", "verifier", command.Timeout, linked.Token);
                string[] required = result.GetProperty("exitCode").GetInt32() == 0 &&
                    !result.GetProperty("timedOut").GetBoolean()
                    ? ["stdout.log", "stderr.log", "command.json", "reward.json"]
                    : ["stdout.log", "stderr.log", "command.json"];
                await backend.transport.ReceiveAsync(backend.ns, pod, "/logs/verifier",
                    request.EvidenceDirectory!, required,
                    CancellationToken.None);
                await proof.CheckAsync(cancellationToken);
                lease.RemoteRetained = true;
                return new(command.Name, result.GetProperty("exitCode").GetInt32(),
                    File.ReadAllText(Path.Combine(request.EvidenceDirectory!, "stdout.log")),
                    File.ReadAllText(Path.Combine(request.EvidenceDirectory!, "stderr.log")),
                    result.GetProperty("durationMilliseconds").GetInt64(),
                    result.GetProperty("timedOut").GetBoolean());
            }
            catch (OperationCanceledException) when (proof.Token.IsCancellationRequested &&
                !cancellationToken.IsCancellationRequested)
            {
                throw new VerifierExecutionException("Kubernetes verifier isolation proof was invalidated",
                    "VerifierKubernetesPolicy");
            }
            catch (KubernetesException exception)
            {
                throw new VerifierExecutionException(exception.Message, "VerifierKubernetes" + exception.Kind);
            }
        }
    }

    internal async Task<KubectlResult> ExecAsync(string pod, IReadOnlyList<string> command,
        CancellationToken cancellationToken, TimeSpan? timeout = null)
    {
        KubectlResult result = await transport.RunAsync(ns,
            new[] { "exec", pod, "--" }.Concat(command).ToArray(),
            cancellationToken: cancellationToken, timeout: timeout);
        KubectlTransport.RequireSuccess(result);
        return result;
    }

    internal Task<KubectlResult> UserAsync(string pod, IReadOnlyList<string> command, CancellationToken cancellationToken) =>
        ExecAsync(pod, UserCommand(command), cancellationToken);

    internal static IReadOnlyList<string> UserCommand(IReadOnlyList<string> command) =>
        new[] { "setpriv", "--reuid=1000", "--regid=1000", "--clear-groups",
            "--no-new-privs", "--bounding-set=-all", "--", "env", "HOME=/home/wharf",
            "XDG_CACHE_HOME=/home/wharf/.cache" }.Concat(command).ToArray();

    private Task<KubectlResult> ShellAsync(string pod, string command, CancellationToken cancellationToken,
        TimeSpan? timeout = null) => ExecAsync(pod, ["/bin/bash", "-lc", command], cancellationToken, timeout);

    private async Task WriteRemoteAsync(string pod, string path, byte[] bytes, CancellationToken cancellationToken)
    {
        KubectlTransport.RequireSuccess(await transport.RunAsync(ns,
            ["exec", "-i", pod, "--", "python3", "-c",
             "import sys; open(sys.argv[1],'wb').write(sys.stdin.buffer.read())", path], bytes, cancellationToken));
    }

    internal void Record(string type, object data)
    {
        lock (evidenceLock)
            File.AppendAllText(Path.Combine(runDirectory, "kubernetes.jsonl"),
                JsonSerializer.Serialize(new { timestamp = DateTimeOffset.UtcNow, type, data }, StateJson.Options) + "\n");
    }

    internal async Task<bool> DeleteOwnedAsync(KubernetesResource resource)
    {
        try
        {
            string path = resource.Kind switch
            {
                "Namespace" => $"/api/v1/namespaces/{resource.Name}",
                "Pod" => $"/api/v1/namespaces/{ns}/pods/{resource.Name}",
                "NetworkPolicy" => $"/apis/networking.k8s.io/v1/namespaces/{ns}/networkpolicies/{resource.Name}",
                _ => throw new KubernetesException("unrecognized owned resource kind")
            };
            await transport.DeleteAsync(resource.Kind == "Namespace" ? null : ns, path, resource.Uid);
            Record("cleanup", new { resource, status = "uid-fenced-delete-accepted" });
            return true;
        }
        catch (Exception exception) when (exception is KubernetesException or IOException)
        {
            cleanupFailed = true;
            Record("cleanup-warning", new { resource, reason = "UID-fenced deletion failed; resource retained" });
            return false;
        }
    }

    public async ValueTask DisposeAsync()
    {
        foreach (KubernetesResourceLease lease in leases)
            await lease.DisposeAsync();
        KubernetesResourceLease[] held = leases.Where(lease => !lease.Deleted).ToArray();
        if (held.Length != 0 || cleanupFailed)
        {
            Record("held-resources", new
            {
                resources = held.Select(lease => lease.Resource).ToArray(),
                reason = "required retention incomplete or cleanup failed; namespace preserved"
            });
            return;
        }
        if (namespaceResource is not null)
            await DeleteOwnedAsync(namespaceResource);
    }

    private static AgentExecutionException AgentFailure(KubernetesException exception) =>
        new(exception.Message, "Kubernetes" + exception.Kind);
}
