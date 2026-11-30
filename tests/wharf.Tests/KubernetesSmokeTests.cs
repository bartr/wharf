using System.Diagnostics;
using System.CommandLine;
using System.Formats.Tar;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Wharf.Agent;
using Wharf.Configuration;
using Wharf.Command;
using Wharf.Copilot;
using Wharf.Execution;
using Wharf.Host;
using Wharf.Kubernetes;
using Wharf.Logging;
using Wharf.Recovery;
using Wharf.Run;
using Wharf.Smoke;
using Wharf.Tasks;
using Wharf.Verifier;

namespace Wharf.Tests;

public sealed class KubernetesSmokeTests
{
    private static string Root
    {
        get
        {
            DirectoryInfo? directory = new(AppContext.BaseDirectory);
            while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "wharf.slnx")))
                directory = directory.Parent;
            return directory!.FullName;
        }
    }

    private static string NewDirectory()
    {
        string path = Path.Combine(Root, ".validation", "kube-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    [Fact]
    public void ExplicitContextIsOneArgumentAndNamespaceNeverMutatesContext()
    {
        var transport = new KubectlTransport("context with spaces;echo unsafe");
        ProcessStartInfo info = transport.StartInfo("owned", ["get", "pods"], TimeSpan.FromSeconds(3));
        Assert.Equal(new[] { "--context", "context with spaces;echo unsafe", "--request-timeout=3s",
            "--namespace", "owned", "get", "pods" }, info.ArgumentList);
        Assert.True(info.RedirectStandardInput);
        Assert.DoesNotContain("-t", info.ArgumentList);
        Assert.False(info.Environment.ContainsKey("WHARF_TOKEN"));
        Assert.Contains("HOME=/home/wharf", KubernetesSmokeBackend.UserCommand(["git", "status"]));
    }

    [Theory]
    [InlineData("copilot", "GitHub Copilot CLI 1.0.117.\nRun 'copilot update' to check for updates.", "1.0.117")]
    [InlineData("claude", "2.1.332 (Claude Code)", "2.1.332")]
    [InlineData("codex", "codex-cli 0.172.0", "0.172.0")]
    public void ActualProviderVersionFormatsRemainExact(string cli, string output, string expected)
    {
        Assert.Equal(expected, KubernetesSmokeBackend.ParseCliVersion(cli, output));
        Assert.Throws<KubernetesException>(() => KubernetesSmokeBackend.ParseCliVersion(cli, "unknown version 1.2.3"));
    }

    [Theory]
    [InlineData("copilot", "GH_TOKEN")]
    [InlineData("claude", "CLAUDE_CODE_OAUTH_TOKEN")]
    [InlineData("codex", "WHARF_CODEX_AUTH_JSON")]
    public void CredentialsExistOnlyInLaunchPayloadNotInvocationArguments(string cli, string variable)
    {
        CopilotInvocation invocation = Invocation(cli) with
        {
            CredentialValue = "synthetic-secret",
            Environment = new Dictionary<string, string>
            {
                ["WHARF_COPILOT_CREDENTIAL_VARIABLE"] = variable,
                ["WHARF_COPILOT_CREDENTIAL_SOURCE"] = "file"
            }
        };
        Dictionary<string, string> payload = KubernetesSmokeBackend.LaunchEnvironment(invocation);
        Assert.Equal("synthetic-secret", payload[variable]);
        Assert.False(payload.ContainsKey("WHARF_COPILOT_CREDENTIAL_SOURCE"));
        Assert.DoesNotContain("synthetic-secret", invocation.RedactedCommand);
        Assert.Throws<KubernetesException>(() => KubernetesSmokeBackend.LaunchEnvironment(
            invocation with { ReadsCredentialFromStdin = true }));
    }

    [Theory]
    [InlineData("ADDED|uid|123|owned", true)]
    [InlineData("MODIFIED|uid|124|owned", true)]
    [InlineData("DELETED|uid|125|owned", true)]
    [InlineData("ERROR|uid|123|owned", false)]
    [InlineData("ADDED||123|owned", false)]
    [InlineData("{broken", false)]
    public void WatchFramesAreStrict(string input, bool valid)
    {
        if (valid)
            Assert.Equal("uid", KubernetesWatchEvent.Parse(input).Uid);
        else
            Assert.Throws<KubernetesException>(() => KubernetesWatchEvent.Parse(input));
    }

    private static byte[] Archive(string name, byte[] bytes, TarEntryType type = TarEntryType.RegularFile)
    {
        using var stream = new MemoryStream();
        using (var writer = new TarWriter(stream, TarEntryFormat.Pax, leaveOpen: true))
        {
            var entry = new PaxTarEntry(type, name);
            if (type == TarEntryType.RegularFile)
                entry.DataStream = new MemoryStream(bytes);
            else
                entry.LinkName = "outside";
            writer.WriteEntry(entry);
        }
        return stream.ToArray();
    }

    [Theory]
    [InlineData("../escape", TarEntryType.RegularFile)]
    [InlineData("/escape", TarEntryType.RegularFile)]
    [InlineData("patch.diff", TarEntryType.SymbolicLink)]
    [InlineData("patch.diff", TarEntryType.HardLink)]
    public void UnsafeArchivesAreNotPublished(string name, TarEntryType type)
    {
        string directory = NewDirectory();
        try
        {
            string destination = Path.Combine(directory, "published");
            Assert.Throws<KubernetesException>(() => KubectlTransport.ExtractValidated(
                Archive(name, [1, 2], type), destination, ["patch.diff"]));
            Assert.False(Directory.Exists(destination));
        }
        finally { Directory.Delete(directory, true); }
    }

    [Fact]
    public void MissingTruncatedAndMismatchedCopiesCannotLookSuccessful()
    {
        string directory = NewDirectory();
        try
        {
            byte[] archive = Archive("patch.diff", [0, 1, 255]);
            string destination = Path.Combine(directory, "published");
            Assert.Throws<KubernetesException>(() => KubectlTransport.ExtractValidated(
                archive, destination, ["stdout.log"]));
            Assert.Throws<KubernetesException>(() => KubectlTransport.ExtractValidated(
                archive[..^600], destination, ["patch.diff"]));
            Assert.Throws<KubernetesException>(() => KubectlTransport.ExtractValidated(
                archive, destination, ["patch.diff"], new Dictionary<string, string> { ["patch.diff"] = "wrong" }));
            Assert.False(Directory.Exists(destination));
            KubectlTransport.ExtractValidated(archive, destination, ["patch.diff"],
                new Dictionary<string, string> { ["patch.diff"] = Convert.ToHexStringLower(SHA256.HashData(new byte[] { 0, 1, 255 })) });
            Assert.Equal(new byte[] { 0, 1, 255 }, File.ReadAllBytes(Path.Combine(destination, "patch.diff")));
        }
        finally { Directory.Delete(directory, true); }
    }

    [Fact]
    public async Task ProcessFailuresDeadlineAndSecretStdinAreBounded()
    {
        string directory = NewDirectory();
        try
        {
            string executable = Path.Combine(directory, "kubectl");
            await File.WriteAllTextAsync(executable, "#!/bin/sh\ncat >/dev/null\nprintf 'failure' >&2\nexit 7\n");
            if (!OperatingSystem.IsWindows())
                File.SetUnixFileMode(executable, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            var transport = new KubectlTransport("explicit", executable);
            KubectlResult failed = await transport.RunAsync("owned", ["exec", "-i", "owned", "--", "reader"],
                Encoding.UTF8.GetBytes("synthetic-secret"));
            Assert.Equal(7, failed.ExitCode);
            KubernetesException failure = Assert.Throws<KubernetesException>(() => KubectlTransport.RequireSuccess(failed));
            Assert.DoesNotContain("synthetic-secret", failure.Message);
            await File.WriteAllTextAsync(executable, "#!/bin/sh\nsleep 30\n");
            await Assert.ThrowsAsync<KubernetesException>(() => transport.RunAsync(null, ["get", "nodes"],
                timeout: TimeSpan.FromMilliseconds(100)));
            using var cancel = new CancellationTokenSource();
            cancel.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => transport.RunAsync(null,
                ["get", "nodes"], cancellationToken: cancel.Token));
        }
        finally { Directory.Delete(directory, true); }
    }

    [Fact]
    public async Task TerminatedWatchIsLossOfProof()
    {
        string directory = NewDirectory();
        try
        {
            string executable = Path.Combine(directory, "kubectl");
            await File.WriteAllTextAsync(executable, "#!/bin/sh\nprintf 'ADDED|uid|1|owned\\n'\n");
            if (!OperatingSystem.IsWindows())
                File.SetUnixFileMode(executable, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            var frames = new List<KubernetesWatchEvent>();
            await Assert.ThrowsAsync<KubernetesException>(() =>
                new KubectlTransport("explicit", executable).WatchAsync("owned", "networkpolicies", frames.Add,
                    CancellationToken.None));
            Assert.Single(frames);
        }
        finally { Directory.Delete(directory, true); }
    }

    [Fact]
    public async Task DeleteUsesUidPreconditionInStdin()
    {
        string directory = NewDirectory();
        try
        {
            string output = Path.Combine(directory, "input");
            string executable = Path.Combine(directory, "kubectl");
            await File.WriteAllTextAsync(executable, $"#!/bin/sh\ncat >'{output}'\nexit 0\n");
            if (!OperatingSystem.IsWindows())
                File.SetUnixFileMode(executable, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            await new KubectlTransport("explicit", executable).DeleteAsync(null, "/api/v1/namespaces/owned", "original-uid");
            using JsonDocument body = JsonDocument.Parse(File.ReadAllText(output));
            Assert.Equal("original-uid", body.RootElement.GetProperty("preconditions").GetProperty("uid").GetString());
        }
        finally { Directory.Delete(directory, true); }
    }

    [Fact]
    public void SupportedFixtureAndSecurityManifestAreExplicit()
    {
        HarborTask task = new HarborTaskLoader().Load(Path.Combine(Root, "smoke", "smoke-tasks"))
            .Single(task => task.TaskId == "smoke-dotnet");
        KubernetesSmokeBackend.ValidateFixture(task);
        Assert.Throws<RunException>(() => KubernetesSmokeBackend.ValidateFixture(task with { TaskId = "other" }));
        Assert.Throws<RunException>(() => KubernetesSmokeBackend.ValidateFixture(task with { EnvironmentImage = "untrusted" }));
        using JsonDocument manifest = JsonDocument.Parse(JsonSerializer.Serialize(
            KubernetesSmokeBackend.PodManifest("owned", "agent", "agent", "node", KubernetesScripts.Reaper)));
        JsonElement spec = manifest.RootElement.GetProperty("spec");
        Assert.Equal("Never", spec.GetProperty("restartPolicy").GetString());
        Assert.False(spec.GetProperty("automountServiceAccountToken").GetBoolean());
        Assert.False(spec.GetProperty("hostPID").GetBoolean());
        Assert.False(spec.GetProperty("hostNetwork").GetBoolean());
        JsonElement container = Assert.Single(spec.GetProperty("containers").EnumerateArray());
        Assert.Equal(KubernetesSmokeBackend.ParentImage, container.GetProperty("image").GetString());
        Assert.Equal("8Gi", container.GetProperty("resources").GetProperty("limits").GetProperty("memory").GetString());
        Assert.False(container.GetProperty("securityContext").GetProperty("allowPrivilegeEscalation").GetBoolean());
        Assert.DoesNotContain("NET_ADMIN", manifest.RootElement.ToString());
        Assert.DoesNotContain("hostPath", manifest.RootElement.ToString());
        KubernetesSmokeBackend.ValidatePodAdmission(manifest.RootElement);
        using JsonDocument changed = JsonDocument.Parse(manifest.RootElement.GetRawText()
            .Replace("\"SETPCAP\"", "\"NET_ADMIN\"", StringComparison.Ordinal));
        Assert.Throws<KubernetesException>(() => KubernetesSmokeBackend.ValidatePodAdmission(changed.RootElement));
        foreach (string extra in new[] { "initContainers", "ephemeralContainers" })
        {
            using JsonDocument injected = JsonDocument.Parse(manifest.RootElement.GetRawText()
                .Replace("\"spec\":{", $"\"spec\":{{\"{extra}\":[{{\"name\":\"unexpected\"}}],", StringComparison.Ordinal));
            Assert.Throws<KubernetesException>(() => KubernetesSmokeBackend.ValidatePodAdmission(injected.RootElement));
        }
    }

    [Fact]
    public void DockerfileSpecificIgnoreAndNestedMountOverridesAreRejected()
    {
        string directory = NewDirectory();
        try
        {
            HarborTask original = new HarborTaskLoader().Load(Path.Combine(Root, "smoke", "smoke-tasks"))
                .Single(task => task.TaskId == "smoke-dotnet");
            foreach (string role in new[] { "environment", "tests" })
            {
                Directory.CreateDirectory(Path.Combine(directory, role, "app"));
                File.Copy(Path.Combine(original.RootPath, role, "Dockerfile"), Path.Combine(directory, role, "Dockerfile"));
                File.WriteAllText(Path.Combine(directory, role, "app", "smoke-dotnet.csproj"), "");
            }
            foreach (string name in new[] { "test.sh", "grader.py", "config.json", "test.patch" })
                File.WriteAllText(Path.Combine(directory, "tests", name), "");
            string manifest = File.ReadAllText(Path.Combine(original.RootPath, "task.toml"));
            File.WriteAllText(Path.Combine(directory, "task.toml"), manifest);
            HarborTask candidate = original with { RootPath = directory };
            KubernetesSmokeBackend.ValidateFixture(candidate);
            string ignore = Path.Combine(directory, "environment", "Dockerfile.dockerignore");
            File.WriteAllText(ignore, "app");
            Assert.Throws<RunException>(() => KubernetesSmokeBackend.ValidateFixture(candidate));
            File.Delete(ignore);
            File.WriteAllText(Path.Combine(directory, "task.toml"),
                manifest.Replace("[verifier.environment]", "[verifier.environment]\nmounts = []", StringComparison.Ordinal));
            Assert.Throws<RunException>(() => KubernetesSmokeBackend.ValidateFixture(candidate));
        }
        finally { Directory.Delete(directory, true); }
    }

    [Theory]
    [InlineData("VerifierKubernetesPolicy")]
    [InlineData("VerifierKubernetesRetention")]
    [InlineData("VerifierKubernetesAdmission")]
    [InlineData("VerifierKubernetesTransport")]
    public void TerminalBackendErrorsDoNotEnterDockerPrefixRetries(string error)
    {
        Assert.False(RunService.ShouldRetryVerifier(error, 0, 2));
        Assert.True(RunService.ShouldRetryVerifier("VerifierTimeout", 0, 2));
        Assert.True(RunService.ShouldRetryVerifier("VerifierInfrastructure", 0, 2));
        Assert.False(RunService.ShouldRetryTrial("failed", "KubernetesRetention", false, 0, 2));
    }

    [Fact]
    public async Task AgentRetentionFailurePreservesPrimaryErrorWithoutResultRead()
    {
        string directory = NewDirectory();
        try
        {
            string source = Path.Combine(directory, "source");
            string workspace = Path.Combine(directory, "workspace");
            Directory.CreateDirectory(source);
            Directory.CreateDirectory(workspace);
            var request = new AgentExecutionRequest("fixture", "parent", source, workspace, "experimental",
                Invocation(), []);
            AgentExecutionException error = await Assert.ThrowsAsync<AgentExecutionException>(() =>
                new AgentExecutionService(new FailedRunner()).ExecuteWithInfrastructureRetryAsync(request, directory,
                    "trial", 1, (_, _, _) => throw new Exception("must not retry"),
                    new FileInfrastructureRetrySink(directory)));
            Assert.Equal("KubernetesRetention", error.ErrorType);
            Assert.False(File.Exists(Path.Combine(directory, "result.json")));
        }
        finally { Directory.Delete(directory, true); }
    }

    private sealed class FailedRunner : IAgentRunner
    {
        public Task<AgentRunResult> RunAsync(AgentExecutionRequest request, CancellationToken cancellationToken) =>
            throw new AgentExecutionException("required copy failed", "KubernetesRetention");
    }

    [Fact]
    public async Task RemoteEvidenceLeaseIsHeldUntilPublication()
    {
        string directory = NewDirectory();
        try
        {
            var backend = new KubernetesSmokeBackend("explicit", "/does-not-exist");
            string result = Path.Combine(directory, "result.json");
            var lease = new KubernetesResourceLease(backend,
                new("Pod", "original", "uid", "agent", "logical"), result);
            await lease.DisposeAsync();
            Assert.False(lease.Deleted);
            File.WriteAllText(result, "{}");
            lease.RemoteRetained = true;
            await lease.DisposeAsync();
            Assert.False(lease.Deleted);
            // Merely finding a result from an earlier retry does not release the current remote lease.
        }
        finally { Directory.Delete(directory, true); }
    }

    [Fact]
    public async Task FailedResultPublicationDoesNotReleaseRunnerEvidence()
    {
        string directory = NewDirectory();
        try
        {
            string source = Path.Combine(directory, "source");
            string workspace = Path.Combine(directory, "workspace");
            Directory.CreateDirectory(source);
            Directory.CreateDirectory(workspace);
            Directory.CreateDirectory(Path.Combine(directory, "result.json"));
            var runner = new PublicationRunner();
            var request = new AgentExecutionRequest("fixture", "parent", source, workspace, "experimental",
                Invocation(), []);
            await Assert.ThrowsAnyAsync<IOException>(() => new AgentExecutionService(runner).ExecuteAsync(request, directory));
            Assert.False(runner.Published);
        }
        finally { Directory.Delete(directory, true); }
    }

    private sealed class PublicationRunner : IAgentRunner
    {
        public bool Published { get; private set; }
        public Task<AgentRunResult> RunAsync(AgentExecutionRequest request, CancellationToken cancellationToken) =>
            Task.FromResult(new AgentRunResult(0, "", "", "", "nonempty patch", TimeSpan.FromSeconds(1)));
        public void EvidencePublished(AgentExecutionRequest request, AgentEvidenceSummary summary) => Published = true;
    }

    [Fact]
    public void MetadataInspectionAllowsKubernetesButContinuationFailsBeforeTaskLoading()
    {
        string directory = NewDirectory();
        try
        {
            HarborTask task = new HarborTaskLoader().Load(Path.Combine(Root, "smoke", "smoke-tasks"))
                .Single(task => task.TaskId == "smoke-dotnet");
            RunConfiguration config = SmokeService.ResolveConfiguration("jobs", cliVersion: "1.0.117",
                environment: new Dictionary<string, string?>(), defaults: new UserConfiguration());
            RetainedRunMetadataStore.Write(directory, task.RootPath, config, [task], "kubernetes", "explicit");
            Assert.Equal("explicit", RetainedRunMetadataStore.Read(directory)!.KubeContext);
            File.WriteAllText(Path.Combine(directory, "run.jsonl"), "");
            RecoveryException error = Assert.Throws<RecoveryException>(() =>
                new RetainedRunResumePlanner().Plan(directory, "not-a-task-directory"));
            Assert.Contains("continuation is unsupported", error.Message);
            RetainedRunMetadataStore.Write(directory, task.RootPath, config, [task], "other", "explicit");
            Assert.Throws<RecoveryException>(() => RetainedRunMetadataStore.Read(directory));
            RetainedRunMetadataStore.Write(directory, task.RootPath, config, [task]);
            Assert.Null(RetainedRunMetadataStore.Read(directory)!.Backend);
        }
        finally { Directory.Delete(directory, true); }
    }

    [Fact]
    public void AdditiveAndModifiedPoliciesFailClosed()
    {
        var policy = new KubernetesResource("NetworkPolicy", "deny", "uid", "verifier", "logical");
        const string valid = """
            {"items":[{"metadata":{"name":"deny","uid":"uid"},"spec":{"podSelector":{"matchLabels":{"wharf.dev/owner":"owned","wharf.dev/role":"verifier"}},"policyTypes":["Egress"],"egress":[]}}]}
            """;
        using JsonDocument expected = JsonDocument.Parse(valid);
        KubernetesPolicyProof.ValidatePolicies(expected.RootElement, policy, "owned");
        foreach (string changed in new[]
        {
            valid.Replace("\"uid\":\"uid\"", "\"uid\":\"replacement\""),
            valid.Replace("\"egress\":[]", "\"egress\":[{}]"),
            valid.Replace("\"items\":[", "\"items\":[{\"metadata\":{\"name\":\"allow\",\"uid\":\"other\"}},")
        })
        {
            using JsonDocument actual = JsonDocument.Parse(changed);
            Assert.Throws<KubernetesException>(() => KubernetesPolicyProof.ValidatePolicies(actual.RootElement, policy, "owned"));
        }
    }

    [Fact]
    public void CompletedBatchCannotSubstituteForRequiredTrialEvidence()
    {
        string directory = NewDirectory();
        try
        {
            string trial = Path.Combine(directory, "run", "trial");
            Directory.CreateDirectory(trial);
            File.WriteAllText(Path.Combine(trial, "result.json"), """{"status":"passed"}""");
            var result = new RunResult("completed", Root, null, 1, directory, directory, "run");
            Assert.False(SmokeService.KubernetesPassed(result, finalProof: true));
            Assert.False(SmokeService.KubernetesPassed(result, finalProof: false));
        }
        finally { Directory.Delete(directory, true); }
    }

    [Fact]
    public async Task VerifierRetentionRequiresTrustedResultPublicationNotStaleFile()
    {
        string directory = NewDirectory();
        try
        {
            string result = Path.Combine(directory, "trial-result.json");
            File.WriteAllText(result, "stale untrusted result");
            Directory.CreateDirectory(Path.Combine(directory, "patch.diff"));
            var lease = new KubernetesResourceLease(new KubernetesSmokeBackend("unused"),
                new("Pod", "owned", "uid", "verifier", "task"), result)
            { RemoteRetained = true };
            var service = new PristineVerifierService(new FilePristineWorkspaceFactory(),
                new RetainingPatchApplier(), new PublicationVerifierRunner(),
                _ => lease.PublicationConfirmed = true);
            var request = new VerifierRequest("task", Path.Combine(directory, "source"),
                Path.Combine(directory, "agent"), "test", [new("test", "unused", TimeSpan.FromSeconds(1))],
                [], []);
            var prepared = new PreparedVerifierRun(request, "patch", directory,
                Path.Combine(directory, "workspace"), false);
            await Assert.ThrowsAnyAsync<Exception>(() => service.VerifyPreparedAsync(prepared));
            Assert.False(lease.CanRelease);
            Assert.Equal("stale untrusted result", File.ReadAllText(result));
            Directory.Delete(Path.Combine(directory, "patch.diff"));
            await service.VerifyPreparedAsync(prepared);
            Assert.True(lease.CanRelease);
        }
        finally { Directory.Delete(directory, true); }
    }

    private sealed class PublicationVerifierRunner : IVerifierRunner
    {
        public Task<VerifierCommandResult> RunAsync(VerifierRequest request, string workspaceDirectory,
            VerifierCommand command, CancellationToken cancellationToken) =>
            Task.FromResult(new VerifierCommandResult(command.Name, 0, "", "", 1, false));
    }

    internal static CopilotInvocation Invocation(string cli = "copilot", string version = "1.0.117") =>
        new("/bin/bash", ["-lc", DeterministicAgent], new Dictionary<string, string>(), false,
            version, version, "deterministic-uncredentialed", "default", "default", [], [], Cli: cli);

    private const string DeterministicAgent = """
        set -euo pipefail
        python3 - <<'PY'
        from pathlib import Path
        path=Path('src/Hello.cs')
        path.write_text(path.read_text().replace('=> "Hello";', '=> "Hello world!";'))
        Path('committed.bin').write_bytes(bytes(range(256)))
        PY
        git add src/Hello.cs committed.bin
        git -c user.name=deterministic -c user.email=deterministic@local -c commit.gpgsign=false commit -qm 'deterministic fixture'
        python3 - <<'PY'
        from pathlib import Path
        Path('untracked.bin').write_bytes(bytes(reversed(range(256))))
        PY
        """;

    [Fact(Skip = "Kubernetes smoke CLI entry point is disabled; backend retained for future evaluation.")]
    [Trait("Category", "KubernetesLive")]
    public async Task ActualUncredentialedRunPipelinePassesUnchangedGrader()
    {
        if (Environment.GetEnvironmentVariable("WHARF_KUBE_INTEGRATION") != "1")
            return;
        string output = Path.Combine(Root, ".validation", "kubernetes-live-" + DateTime.UtcNow.ToString("yyyyMMddHHmmss"));
        using WharfLogger logger = WharfLogger.Create(new WharfConfiguration { Verbosity = 1 });
        var service = new SmokeService
        {
            KubernetesInvocationFactory = _ => Invocation(),
            KubernetesBackendFactory = context => new KubernetesSmokeBackend(context)
            {
                Hooks = new(AgentPrepared: async (backend, pod, token) =>
                {
                    await backend.InstallAndProbeCliAsync(pod, "claude", "2.1.332", token);
                    await backend.InstallAndProbeCliAsync(pod, "codex", "0.172.0", token);
                    JsonElement stopped = await backend.RunRemoteAsync(pod,
                        ["python3", "-c",
                         "import subprocess,time; subprocess.Popen(['python3','-c','import time; time.sleep(60)'],start_new_session=True); time.sleep(60)"],
                        [], "/usr/bin", "/workspace", "/logs/agent", "probe", TimeSpan.FromMilliseconds(500), token);
                    Assert.True(stopped.GetProperty("timedOut").GetBoolean());
                    KubectlResult remaining = await backend.ExecAsync(pod, ["python3", "-c",
                        """
                        import os
                        live=[]
                        for n in os.listdir('/proc'):
                            if not n.isdigit(): continue
                            try:
                                if any(x.startswith('Uid:') and x.split()[1]=='1000' for x in open('/proc/'+n+'/status')): live.append(n)
                            except FileNotFoundError: pass
                        print(len(live))
                        """], token);
                    Assert.Equal("0", remaining.Text.Trim());
                    backend.Record("live-remote-deadline-reaping-test", new { pod, stopped, uid1000Remaining = 0 });
                })
            }
        };
        int exit = await CommandTree.Create(new WharfConfiguration(), CancellationToken.None, () => service).Parse(
            ["smoke", "--kube-context", "wharf", "--tasks", Path.Combine(Root, "smoke", "smoke-tasks"),
             "--include", "smoke-dotnet", "--output-directory", output, "--cli", "copilot",
             "--cli-version", "1.0.117", "--model", "deterministic-uncredentialed", "--verbose"])
            .InvokeAsync();
        Assert.Equal(0, exit);
        string run = Directory.EnumerateFiles(output, "run-plan.json", SearchOption.AllDirectories).Single();
        string trial = Directory.EnumerateFiles(output, "trial-result.json", SearchOption.AllDirectories).Single();
        using JsonDocument verification = JsonDocument.Parse(File.ReadAllText(trial));
        Assert.Equal("passed", verification.RootElement.GetProperty("status").GetString());
        using JsonDocument reward = JsonDocument.Parse(File.ReadAllText(Path.Combine(Path.GetDirectoryName(trial)!, "reward.json")));
        Assert.Equal(1, reward.RootElement.GetProperty("reward").GetInt32());
        Assert.Equal(1, reward.RootElement.GetProperty("f2p").GetDouble());
        Assert.Equal(1, reward.RootElement.GetProperty("p2p").GetDouble());
        string patchPath = Directory.EnumerateFiles(output, "model.patch", SearchOption.AllDirectories).Single();
        string patch = File.ReadAllText(patchPath);
        Assert.Contains("GIT binary patch", patch);
        Assert.Contains("committed.bin", patch);
        Assert.Contains("untracked.bin", patch);
        string applied = Path.Combine(output, "binary-patch-validation");
        Directory.CreateDirectory(Path.Combine(applied, "src"));
        File.Copy(Path.Combine(Root, "smoke", "smoke-tasks", "smoke-dotnet", "environment", "app", "src", "Hello.cs"),
            Path.Combine(applied, "src", "Hello.cs"));
        using (var apply = new Process
        {
            StartInfo = new ProcessStartInfo("git")
            {
                WorkingDirectory = applied,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                ArgumentList = { "apply", "--no-index", "--binary", patchPath }
            }
        })
        {
            // Do not let the enclosing checkout silently exclude this independent fixture.
            apply.StartInfo.Environment["GIT_CEILING_DIRECTORIES"] = output;
            apply.Start();
            Task<string> error = apply.StandardError.ReadToEndAsync();
            await apply.WaitForExitAsync();
            Assert.True(apply.ExitCode == 0, await error);
        }
        Assert.Equal(Enumerable.Range(0, 256).Select(value => (byte)value).ToArray(),
            File.ReadAllBytes(Path.Combine(applied, "committed.bin")));
        Assert.Equal(Enumerable.Range(0, 256).Reverse().Select(value => (byte)value).ToArray(),
            File.ReadAllBytes(Path.Combine(applied, "untracked.bin")));
        File.WriteAllText(Path.Combine(applied, "validation.json"), JsonSerializer.Serialize(new
        {
            committedSha256 = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(Path.Combine(applied, "committed.bin")))),
            untrackedSha256 = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(Path.Combine(applied, "untracked.bin")))),
            exactExpectedBytes = true
        }));
        string evidence = File.ReadAllText(Path.Combine(Path.GetDirectoryName(run)!, "kubernetes.jsonl"));
        Assert.True(evidence.IndexOf("policy-admitted", StringComparison.Ordinal) <
            evidence.IndexOf("hidden-transfer-admitted", StringComparison.Ordinal));
        Assert.Contains("final-policy-proof", evidence);
        Assert.Contains("uid-fenced-delete-accepted", evidence);
        Assert.Contains("2.1.332", evidence);
        Assert.Contains("0.172.0", evidence);
        Assert.Contains("live-remote-deadline-reaping-test", evidence);
    }

    [Fact]
    [Trait("Category", "KubernetesLive")]
    public void VerifierOnlyTimeoutRetryKeepsSingleAgentAndExactPatch()
    {
        if (Environment.GetEnvironmentVariable("WHARF_KUBE_INTEGRATION") != "1")
            return;
        string output = Path.Combine(Root, ".validation", "kubernetes-retry-" + DateTime.UtcNow.ToString("yyyyMMddHHmmss"));
        using WharfLogger logger = WharfLogger.Create(new WharfConfiguration { Verbosity = 1 });
        var service = new SmokeService
        {
            KubernetesInvocationFactory = _ => Invocation(),
            KubernetesBackendFactory = context => new KubernetesSmokeBackend(context)
            {
                Hooks = new(VerifierCommand: (retry, command) => retry == 0
                    ? command with { Command = "sleep 60", Timeout = TimeSpan.FromMilliseconds(500) } : command)
            }
        };
        SmokeResult result = service.Run(Path.Combine(Root, "smoke", "smoke-tasks"), output,
            new HostCheckReport([]), logger, include: "smoke-dotnet", cliVersion: "1.0.117",
            defaults: new UserConfiguration(RetainWorkspaces: false,
                Retries: new RetryPolicy(MaxAttempts: 1, BackoffSeconds: 0)), kubeContext: "wharf");
        Assert.Equal(0, result.ExitCode);
        string patch = Directory.EnumerateFiles(output, "model.patch", SearchOption.AllDirectories).Single();
        string agent = Directory.EnumerateFiles(output, "result.json", SearchOption.AllDirectories)
            .Single(path => Path.GetFileName(Path.GetDirectoryName(path)) == "agent");
        Assert.Equal(File.ReadAllBytes(Path.Combine(Path.GetDirectoryName(agent)!, "patch.diff")), File.ReadAllBytes(patch));
        Assert.Single(Directory.EnumerateDirectories(output, "retry-1", SearchOption.AllDirectories));
        string evidence = File.ReadAllText(Directory.EnumerateFiles(output, "kubernetes.jsonl", SearchOption.AllDirectories).Single());
        using JsonDocument agentResult = JsonDocument.Parse(File.ReadAllText(agent));
        Assert.Equal(JsonValueKind.Null, agentResult.RootElement.GetProperty("cost").ValueKind);
        Assert.Equal(1, evidence.Split('\n').Count(line => line.Contains("\"role\":\"agent\"", StringComparison.Ordinal) &&
            line.Contains("\"type\":\"resource\"", StringComparison.Ordinal)));
        Assert.Equal(2, evidence.Split('\n').Count(line => line.Contains("\"role\":\"verifier\"", StringComparison.Ordinal) &&
            line.Contains("\"type\":\"resource\"", StringComparison.Ordinal)));
    }

    [Fact]
    [Trait("Category", "DockerLive")]
    public void UncredentialedDockerSmokeStillRunsExistingPipeline()
    {
        if (Environment.GetEnvironmentVariable("WHARF_DOCKER_INTEGRATION") != "1")
            return;
        string output = Path.Combine(Root, ".validation", "docker-smoke-" + DateTime.UtcNow.ToString("yyyyMMddHHmmss"));
        using WharfLogger logger = WharfLogger.Create(new WharfConfiguration { Verbosity = 1 });
        var service = new SmokeService(runService: new RunService(invocationFactory: _ => Invocation()));
        SmokeResult result = service.Run(Path.Combine(Root, "smoke", "smoke-tasks"), output,
            new HostCheckReport([]), logger, include: "smoke-dotnet", cliVersion: "1.0.117",
            defaults: new UserConfiguration(RetainWorkspaces: false));
        Assert.Equal(0, result.ExitCode);
        using JsonDocument trial = JsonDocument.Parse(File.ReadAllText(
            Directory.EnumerateFiles(output, "trial-result.json", SearchOption.AllDirectories).Single()));
        Assert.Equal("passed", trial.RootElement.GetProperty("status").GetString());
    }

    [Fact]
    [Trait("Category", "KubernetesLive")]
    public async Task RequiredCopyLossHoldsPodUntilExplicitPartialRecovery()
    {
        if (Environment.GetEnvironmentVariable("WHARF_KUBE_INTEGRATION") != "1")
            return;
        string output = Path.Combine(Root, ".validation", "kubernetes-copy-loss-" + DateTime.UtcNow.ToString("yyyyMMddHHmmss"));
        var backend = new KubernetesSmokeBackend("wharf")
        {
            Hooks = new(BeforeAgentRetention: async (owner, pod, token) =>
                await owner.ExecAsync(pod, ["rm", "/logs/agent/stdout.log"], token))
        };
        using WharfLogger logger = WharfLogger.Create(new WharfConfiguration { Verbosity = 1 });
        var service = new SmokeService
        {
            KubernetesInvocationFactory = _ => Invocation(),
            KubernetesBackendFactory = _ => backend
        };
        SmokeResult result = service.Run(Path.Combine(Root, "smoke", "smoke-tasks"), output,
            new HostCheckReport([]), logger, include: "smoke-dotnet", cliVersion: "1.0.117",
            defaults: new UserConfiguration(RetainWorkspaces: false), kubeContext: "wharf");
        Assert.NotEqual(0, result.ExitCode);
        KubernetesResourceLease agent = Assert.Single(backend.OwnedLeases);
        Assert.False(agent.Deleted);
        string evidence = File.ReadAllText(Directory.EnumerateFiles(output, "kubernetes.jsonl", SearchOption.AllDirectories).Single());
        Assert.Contains("held-resources", evidence);
        Assert.DoesNotContain("hidden-transfer-admitted", evidence);
        await RecoverHeldAsync(backend, output);
        Assert.True(agent.Deleted);
    }

    [Theory]
    [InlineData("additive-policy")]
    [InlineData("endpoint-loss")]
    [Trait("Category", "KubernetesLive")]
    public async Task ActualProofInterferencePreventsHiddenTransfer(string mode)
    {
        if (Environment.GetEnvironmentVariable("WHARF_KUBE_INTEGRATION") != "1")
            return;
        string output = Path.Combine(Root, ".validation", "kubernetes-policy-interference-" + mode + "-" + DateTime.UtcNow.ToString("yyyyMMddHHmmss"));
        KubernetesResource? interference = null;
        var backend = new KubernetesSmokeBackend("wharf")
        {
            Hooks = new(BeforeHiddenTransfer: async (owner, pod, token) =>
            {
                if (mode == "endpoint-loss")
                {
                    KubernetesResource endpoint = owner.OwnedLeases.Single(lease => lease.Resource.Role == "endpoint").Resource;
                    KubectlResult stopped = await new KubectlTransport("wharf").RunAsync(owner.NamespaceName,
                        ["exec", endpoint.Name, "--", "kill", "-TERM", "1"], cancellationToken: token);
                    bool terminated = false;
                    for (int attempt = 0; attempt < 20 && !terminated; attempt++)
                    {
                        using JsonDocument actual = await new KubectlTransport("wharf").JsonAsync(owner.NamespaceName,
                            ["get", "pod", endpoint.Name, "-o", "json"], cancellationToken: token);
                        Assert.Equal(endpoint.Uid, actual.RootElement.GetProperty("metadata").GetProperty("uid").GetString());
                        JsonElement state = actual.RootElement.GetProperty("status").GetProperty("containerStatuses")[0].GetProperty("state");
                        terminated = state.TryGetProperty("terminated", out _);
                        if (terminated)
                            owner.Record("live-test-endpoint-loss", new { endpoint, stopped.ExitCode, state });
                        else
                            await Task.Delay(250, token);
                    }
                    Assert.True(terminated, "The owned endpoint must actually terminate, not merely receive a signal.");
                    return;
                }
                using JsonDocument created = await new KubectlTransport("wharf").JsonAsync(owner.NamespaceName,
                    ["create", "-f", "-", "-o", "json"], new
                    {
                        apiVersion = "networking.k8s.io/v1",
                        kind = "NetworkPolicy",
                        metadata = new { name = "owned-test-interference", @namespace = owner.NamespaceName },
                        spec = new { podSelector = new { }, policyTypes = new[] { "Egress" }, egress = new[] { new { } } }
                    }, token);
                interference = new("NetworkPolicy", "owned-test-interference",
                    created.RootElement.GetProperty("metadata").GetProperty("uid").GetString()!, "test-interference", pod);
                owner.Record("live-test-interference", interference);
            })
        };
        using WharfLogger logger = WharfLogger.Create(new WharfConfiguration { Verbosity = 1 });
        var service = new SmokeService
        {
            KubernetesInvocationFactory = _ => Invocation(),
            KubernetesBackendFactory = _ => backend
        };
        SmokeResult result = service.Run(Path.Combine(Root, "smoke", "smoke-tasks"), output,
            new HostCheckReport([]), logger, include: "smoke-dotnet", cliVersion: "1.0.117",
            defaults: new UserConfiguration(RetainWorkspaces: false), kubeContext: "wharf");
        Assert.NotEqual(0, result.ExitCode);
        string evidence = File.ReadAllText(Directory.EnumerateFiles(output, "kubernetes.jsonl", SearchOption.AllDirectories).Single());
        Assert.Contains("policy-admitted", evidence);
        Assert.DoesNotContain("hidden-transfer-admitted", evidence);
        KubernetesResourceLease verifier = backend.OwnedLeases.Single(lease => lease.Resource.Role == "verifier");
        Assert.False(verifier.Deleted);
        await backend.ExecAsync(verifier.Resource.Name,
            ["/bin/bash", "-lc", "test ! -e /tests/test.sh && test ! -e /logs/artifacts/model.patch"], CancellationToken.None);
        if (mode == "additive-policy")
        {
            Assert.NotNull(interference);
            Assert.True(await backend.DeleteOwnedAsync(interference!));
        }
        else
            Assert.Contains("live-test-endpoint-loss", evidence);
        await RecoverHeldAsync(backend, output);
        Assert.True(verifier.Deleted);
    }

    private static async Task RecoverHeldAsync(KubernetesSmokeBackend backend, string output)
    {
        var transport = new KubectlTransport("wharf");
        foreach (KubernetesResourceLease lease in backend.OwnedLeases.Where(lease => !lease.Deleted))
        {
            string retained = Path.Combine(output, "explicit-partial-recovery", lease.Resource.Name);
            Directory.CreateDirectory(retained);
            using JsonDocument actual = await transport.JsonAsync(backend.NamespaceName,
                ["get", lease.Resource.Kind.ToLowerInvariant(), lease.Resource.Name, "-o", "json"]);
            Assert.Equal(lease.Resource.Uid, actual.RootElement.GetProperty("metadata").GetProperty("uid").GetString());
            File.WriteAllText(Path.Combine(retained, "resource.json"), actual.RootElement.GetRawText());
            if (lease.Resource.Role is "agent" or "verifier")
            {
                await transport.ReceiveAsync(backend.NamespaceName, lease.Resource.Name, "/logs/" + lease.Resource.Role,
                    retained, [], CancellationToken.None);
                await transport.ReceiveAsync(backend.NamespaceName, lease.Resource.Name, "/opt/wharf/control",
                    Path.Combine(retained, "protected-control"), [], CancellationToken.None);
            }
            backend.Record("explicit-test-partial-recovery", new
            {
                resource = lease.Resource,
                retained,
                outcome = "failed trial remains failed; existing partial evidence retained before cleanup"
            });
            lease.Retained = true;
        }
        await backend.DisposeAsync();
    }

    [Fact]
    [Trait("Category", "KubernetesLive")]
    public async Task ActualFramedTransportWatchHasInitialHandshake()
    {
        if (Environment.GetEnvironmentVariable("WHARF_KUBE_INTEGRATION") != "1")
            return;
        var transport = new KubectlTransport("wharf");
        string ns = "wharf-watch-" + Guid.NewGuid().ToString("N")[..16];
        using JsonDocument created = await transport.JsonAsync(null, ["create", "-f", "-", "-o", "json"],
            new { apiVersion = "v1", kind = "Namespace", metadata = new { name = ns } });
        string uid = created.RootElement.GetProperty("metadata").GetProperty("uid").GetString()!;
        try
        {
            await Assert.ThrowsAsync<KubernetesException>(() =>
                transport.DeleteAsync(null, "/api/v1/namespaces/" + ns, Guid.NewGuid().ToString()));
            using JsonDocument retained = await transport.JsonAsync(null, ["get", "namespace", ns, "-o", "json"]);
            Assert.Equal(uid, retained.RootElement.GetProperty("metadata").GetProperty("uid").GetString());
            using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            var initial = new TaskCompletionSource<KubernetesWatchEvent>(TaskCreationOptions.RunContinuationsAsynchronously);
            Task watch = transport.WatchAsync(ns, "namespace/" + ns, frame => initial.TrySetResult(frame), cancel.Token);
            if (await Task.WhenAny(watch, initial.Task) == watch)
                await watch;
            KubernetesWatchEvent frame = await initial.Task;
            Assert.Equal(uid, frame.Uid);
            cancel.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => watch);
        }
        finally { await transport.DeleteAsync(null, "/api/v1/namespaces/" + ns, uid); }
    }

    [Theory]
    [InlineData("watch")]
    [InlineData("poll")]
    [Trait("Category", "KubernetesLive")]
    public async Task InjectedControllerTransportLossCannotAcceptRemoteCompletion(string mode)
    {
        if (Environment.GetEnvironmentVariable("WHARF_KUBE_INTEGRATION") != "1")
            return;
        string output = Path.Combine(Root, ".validation", "kubernetes-transport-" + mode + "-" + DateTime.UtcNow.ToString("yyyyMMddHHmmss"));
        Directory.CreateDirectory(output);
        string wrapper = Path.Combine(output, "fault-kubectl");
        string actual = Environment.GetEnvironmentVariable("PATH")!.Split(Path.PathSeparator)
            .Select(path => Path.Combine(path, "kubectl")).First(File.Exists);
        await File.WriteAllTextAsync(wrapper, $$"""
            #!/usr/bin/python3
            import os,sys,subprocess
            real={{JsonSerializer.Serialize(actual)}}
            mode={{JsonSerializer.Serialize(mode)}}
            flag={{JsonSerializer.Serialize(Path.Combine(output, "injected-once"))}}
            args=sys.argv[1:]
            if mode=='poll' and any("path='/opt/wharf/control/command.json'" in arg for arg in args) and not os.path.exists(flag):
                open(flag,'w').write('injected transport loss; no remote deletion')
                sys.exit(7)
            if mode=='watch' and '--watch' in args:
                p=subprocess.Popen([real]+args,stdin=subprocess.DEVNULL,stdout=subprocess.PIPE,stderr=subprocess.PIPE)
                frame=p.stdout.readline()
                sys.stdout.buffer.write(frame);sys.stdout.flush()
                p.terminate();p.wait(timeout=10)
                sys.exit(0)
            os.execv(real,[real]+args)
            """);
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(wrapper, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        var backend = new KubernetesSmokeBackend("wharf", wrapper);
        using WharfLogger logger = WharfLogger.Create(new WharfConfiguration { Verbosity = 1 });
        var service = new SmokeService
        {
            KubernetesInvocationFactory = _ => Invocation(),
            KubernetesBackendFactory = _ => backend
        };
        SmokeResult result = service.Run(Path.Combine(Root, "smoke", "smoke-tasks"), output,
            new HostCheckReport([]), logger, include: "smoke-dotnet", cliVersion: "1.0.117",
            defaults: new UserConfiguration(RetainWorkspaces: false), kubeContext: "wharf");
        Assert.NotEqual(0, result.ExitCode);
        Assert.Contains(backend.OwnedLeases, lease => !lease.Deleted);
        Assert.Empty(Directory.EnumerateFiles(output, "trial-result.json", SearchOption.AllDirectories));
        string evidence = File.ReadAllText(Directory.EnumerateFiles(output, "kubernetes.jsonl", SearchOption.AllDirectories).Single());
        Assert.Contains("held-resources", evidence);
        if (mode == "poll")
        {
            Assert.Contains("remote-stop", evidence);
            Assert.Contains("partial-agent-recovery", evidence);
        }
        await RecoverHeldAsync(backend, output);
    }
}
