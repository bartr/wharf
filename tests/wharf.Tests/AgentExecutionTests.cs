using Wharf.Agent;
using Wharf.Copilot;
using Wharf.Execution;
using Wharf.Image;
using Wharf.Run;

namespace Wharf.Tests;

public sealed class AgentExecutionTests
{
    [Fact]
    public void LocalInvocationKeepsBearerValueOutOfDockerArguments()
    {
        using TemporaryDirectory source = new();
        using TemporaryDirectory workspace = new();
        AgentExecutionRequest request = Request(source.Path, workspace.Path);
        request = request with
        {
            Invocation = request.Invocation with
            {
                CredentialValue = "synthetic-relay-secret",
                Environment = new Dictionary<string, string>
                {
                    ["WHARF_COPILOT_CREDENTIAL_VARIABLE"] = "COPILOT_PROVIDER_BEARER_TOKEN",
                    ["COPILOT_OFFLINE"] = "true",
                    ["COPILOT_PROVIDER_BASE_URL"] = "http://127.0.0.1:8080/v1"
                },
                LocalProvider = new("local", "http://127.0.0.1:8080/v1", "qwen", 24000, 4096)
            }
        };
        IReadOnlyList<string> arguments = DockerAgentRunner.BuildAgentArguments(request, "agent-test");
        AssertArgumentsContain(arguments, "-e", "COPILOT_PROVIDER_BEARER_TOKEN");
        AssertArgumentsContain(arguments, "--env", "COPILOT_OFFLINE=true");
        AssertArgumentsContain(arguments, "--env", "COPILOT_PROVIDER_BASE_URL=http://127.0.0.1:8080/v1");
        Assert.DoesNotContain(arguments, argument => argument.Contains("synthetic-relay-secret", StringComparison.Ordinal));
        Assert.DoesNotContain("GH_TOKEN", arguments);
        Assert.Contains(arguments, argument => argument.Contains(
            "unset GH_TOKEN GITHUB_TOKEN COPILOT_GITHUB_TOKEN COPILOT_PROVIDERS_CONFIG", StringComparison.Ordinal));
        AssertArgumentsContain(
            DockerAgentWorkspacePreparer.BuildContainerCreateArguments(request, "agent-test"), "--dns", "127.0.0.1");
        AssertNoMountArguments(arguments);
    }

    [Fact]
    public async Task DockerRunnerRejectsUnvalidatedLocalRelayBeforeDockerExecution()
    {
        using TemporaryDirectory source = new();
        using TemporaryDirectory workspace = new();
        AgentExecutionRequest request = Request(source.Path, workspace.Path);
        request = request with
        {
            Invocation = request.Invocation with
            {
                LocalProvider = new("local", "http://127.0.0.1:8080/v1", "qwen", 24000, 4096)
            }
        };
        var runner = new DockerAgentRunner();
        Assert.Contains("source-restricted relay", (await Assert.ThrowsAsync<AgentExecutionException>(
            () => runner.RunAsync(request, CancellationToken.None))).Message);
    }

    [Fact]
    public async Task LocalEndpointFailureIsRetainedAsFailureNotSuccess()
    {
        using TemporaryDirectory source = new();
        using TemporaryDirectory workspace = new();
        using TemporaryDirectory evidence = new();
        AgentExecutionRequest request = Request(source.Path, workspace.Path);
        request = request with
        {
            Invocation = request.Invocation with
            {
                LocalProvider = new("local", "http://127.0.0.1:8080/v1", "qwen", 24000, 4096)
            }
        };
        var service = new AgentExecutionService(new FakeAgentRunner(
            new AgentRunResult(1, "", "local provider connection refused", "", "", TimeSpan.Zero)));
        AgentEvidenceSummary summary = await service.ExecuteAsync(request, evidence.Path);
        Assert.Equal("failed", summary.Status);
        Assert.Equal(1, summary.ExitCode);
        Assert.Contains("local provider connection refused", File.ReadAllText(Path.Combine(evidence.Path, "stderr.log")));
        Assert.Null(summary.Cost);
    }

    [Fact]
    public void IsolatedTrialImageUsesPulledImageAsParent()
    {
        string dockerfile = DockerAgentImagePreparer.BuildIsolatedImageDockerfile(
            "public.ecr.aws/example/task:v1",
            "task__run:latest");

        Assert.Equal(
            "FROM public.ecr.aws/example/task:v1" + Environment.NewLine +
            "LABEL com.bartr.wharf.trial-image=\"task__run:latest\"" +
            Environment.NewLine,
            dockerfile);

        Assert.Equal(
            [
                "image", "build",
                "--pull=false",
                "--file", "/evidence/Dockerfile.wharf",
                "--tag", "task__run:latest",
                "/evidence"
            ],
            DockerAgentImagePreparer.BuildIsolatedImageArguments(
                "/evidence/Dockerfile.wharf",
                "task__run:latest",
                "/evidence"));
    }

    [Fact]
    public async Task CapturesPatchTrajectoryLogsTimingAndUsage()
    {
        using TemporaryDirectory source = new();
        using TemporaryDirectory workspace = new();
        using TemporaryDirectory evidence = new();
        var runner = new FakeAgentRunner(new AgentRunResult(
            0, "stdout", "stderr", """{"event":"step"}""",
            "diff --git a/file b/file", TimeSpan.FromMilliseconds(12), 100, 3, 2, 0.04m));
        var service = new AgentExecutionService(runner);

        AgentEvidenceSummary summary = await service.ExecuteAsync(
            Request(source.Path, workspace.Path),
            evidence.Path);

        Assert.Equal("completed", summary.Status);
        Assert.Equal(100, summary.Tokens);
        Assert.DoesNotContain("\"cpuSet\"",
            File.ReadAllText(Path.Combine(evidence.Path, "result.json")));
        Assert.Equal("diff --git a/file b/file", File.ReadAllText(Path.Combine(evidence.Path, "patch.diff")));
        Assert.True(File.Exists(Path.Combine(evidence.Path, "result.json")));
    }

    [Fact]
    public async Task EmptyPatchIsUnfinishedAndEvidenceIsRetained()
    {
        using TemporaryDirectory source = new();
        using TemporaryDirectory workspace = new();
        using TemporaryDirectory evidence = new();
        var service = new AgentExecutionService(
            new FakeAgentRunner(new AgentRunResult(0, "out", "", "trace", "", TimeSpan.Zero)));

        AgentExecutionException exception = await Assert.ThrowsAsync<AgentExecutionException>(
            () => service.ExecuteAsync(Request(source.Path, workspace.Path), evidence.Path));

        Assert.Equal("AgentUnfinished", exception.ErrorType);
        Assert.Contains("\"status\":\"unfinished\"", File.ReadAllText(Path.Combine(evidence.Path, "result.json")));
    }

    [Fact]
    public async Task NonzeroExitWithoutPatchIsFailedRatherThanUnfinished()
    {
        using TemporaryDirectory source = new();
        using TemporaryDirectory workspace = new();
        using TemporaryDirectory evidence = new();
        var service = new AgentExecutionService(
            new FakeAgentRunner(new AgentRunResult(1, "out", "error", "trace", "", TimeSpan.Zero)));

        AgentEvidenceSummary summary = await service.ExecuteAsync(
            Request(source.Path, workspace.Path),
            evidence.Path);

        Assert.Equal("failed", summary.Status);
        Assert.Null(summary.ErrorType);
    }

    [Fact]
    public async Task CgroupOomFailsWithTypedRetainedError()
    {
        using TemporaryDirectory source = new();
        using TemporaryDirectory workspace = new();
        using TemporaryDirectory evidence = new();
        var service = new AgentExecutionService(
            new FakeAgentRunner(new AgentRunResult(
                137,
                "partial output",
                "",
                "trace",
                "",
                TimeSpan.FromSeconds(3),
                OutOfMemory: true)));

        AgentEvidenceSummary summary = await service.ExecuteAsync(
            Request(source.Path, workspace.Path),
            evidence.Path);

        Assert.Equal("failed", summary.Status);
        Assert.Equal("OutOfMemory", summary.ErrorType);
        Assert.Equal("agent container reported a cgroup OOM kill", summary.Error);
        Assert.Contains("\"schemaVersion\":\"1.1\"", File.ReadAllText(
            Path.Combine(evidence.Path, "result.json")));
    }

    [Fact]
    public async Task AgentTimeoutFailsWithTypedRetainedError()
    {
        using TemporaryDirectory source = new();
        using TemporaryDirectory workspace = new();
        using TemporaryDirectory evidence = new();
        var service = new AgentExecutionService(
            new FakeAgentRunner(new AgentRunResult(
                143,
                "partial output",
                "",
                "trace",
                "partial patch",
                TimeSpan.FromSeconds(5400),
                TimedOut: true)));

        AgentEvidenceSummary summary = await service.ExecuteAsync(
            Request(source.Path, workspace.Path),
            evidence.Path);

        Assert.Equal("failed", summary.Status);
        Assert.Equal("AgentTimeout", summary.ErrorType);
        Assert.Equal("agent execution exceeded its timeout", summary.Error);
    }

    [Fact]
    public void RejectsSharedAgentAndVerifierWorkspace()
    {
        using TemporaryDirectory source = new();
        var request = Request(source.Path, source.Path);

        Assert.Throws<AgentExecutionException>(request.Validate);
    }

    [Fact]
    public void RejectsHiddenMaterialInsideAgentMount()
    {
        using TemporaryDirectory source = new();
        using TemporaryDirectory workspace = new();
        string hidden = Path.Combine(workspace.Path, "hidden-tests");
        Directory.CreateDirectory(hidden);

        Assert.Throws<AgentExecutionException>(
            () => Request(source.Path, workspace.Path, [hidden]).Validate());
    }

    [Fact]
    public void CreatesMountlessContainerAndInitializesWorkspaceInsideIt()
    {
        using TemporaryDirectory source = new();
        using TemporaryDirectory workspace = new();
        AgentExecutionRequest request = Request(source.Path, workspace.Path);

        IReadOnlyList<string> create =
            DockerAgentWorkspacePreparer.BuildContainerCreateArguments(request, "task-agent");
        IReadOnlyList<string> arguments =
            DockerAgentWorkspacePreparer.BuildWorkspaceInitializationArguments(request, "task-agent");

        Assert.Equal("create", create[0]);
        AssertArgumentsContain(create, "--name", "task-agent");
        AssertArgumentsContain(create, "--label", "com.bartr.wharf.managed=true");
        AssertArgumentsContain(create, "--network", request.Network);
        Assert.DoesNotContain("--dns", create);
        AssertArgumentsContain(create, "--memory", "8g");
        AssertArgumentsContain(create, "--pids-limit", "1024");
        Assert.DoesNotContain("--cpuset-cpus", create);
        Assert.DoesNotContain("--cpus", create);
        AssertNoMountArguments(create);
        Assert.Equal("exec", arguments[0]);
        AssertArgumentsContain(arguments, "--user", "0:0");
        Assert.Contains("task-agent", arguments);
        AssertNoMountArguments(arguments);
        Assert.Contains(
            arguments,
            argument => argument.Contains("cp -a /app/. /workspace/", StringComparison.Ordinal) &&
                argument.Contains("chown -R 1000:1000", StringComparison.Ordinal));
    }

    [Fact]
    public void ValidatesCachedCopilotAsUid1000DuringWorkspacePreparation()
    {
        using TemporaryDirectory source = new();
        using TemporaryDirectory workspace = new();
        AgentExecutionRequest request = Request(source.Path, workspace.Path);

        IReadOnlyList<string> arguments =
            DockerAgentWorkspacePreparer.BuildWorkspaceSetupArguments(request, "task-setup");

        Assert.Equal("exec", arguments[0]);
        AssertArgumentsContain(arguments, "--user", "1000:1000");
        Assert.Contains("task-setup", arguments);
        AssertNoMountArguments(arguments);
        AssertArgumentsContain(arguments, "--env", "HOME=/home/wharf");
        AssertArgumentsContain(arguments, "--env", "XDG_CACHE_HOME=/home/wharf/.cache");
        Assert.Contains(arguments, argument =>
            argument.Contains(
                "/opt/wharf/copilot/node_modules/@github/copilot/package.json",
                StringComparison.Ordinal) &&
            argument.Contains("expected 1.2.3", StringComparison.Ordinal));
        Assert.DoesNotContain(
            arguments,
            argument => argument.Contains("npm install", StringComparison.Ordinal));
        Assert.DoesNotContain(
            arguments,
            argument => argument.Contains("HOME=/workspace", StringComparison.Ordinal));
    }

    [Fact]
    public void RunsAgentAsUid1000WithoutHostMounts()
    {
        using TemporaryDirectory source = new();
        using TemporaryDirectory workspace = new();
        AgentExecutionRequest request = Request(source.Path, workspace.Path);

        IReadOnlyList<string> arguments =
            DockerAgentRunner.BuildAgentArguments(request, "task-agent");

        Assert.Equal("exec", arguments[0]);
        AssertArgumentsContain(arguments, "--user", "1000:1000");
        Assert.Contains("task-agent", arguments);
        AssertNoMountArguments(arguments);
        AssertArgumentsContain(arguments, "--env", "HOME=/home/wharf");
        AssertArgumentsContain(arguments, "--env", "XDG_CACHE_HOME=/home/wharf/.cache");
        int pnpmEnvironmentIndex = arguments.ToList().IndexOf(
            "NPM_CONFIG_MANAGE_PACKAGE_MANAGER_VERSIONS=false");
        Assert.True(pnpmEnvironmentIndex > 0);
        Assert.Equal("--env", arguments[pnpmEnvironmentIndex - 1]);
        Assert.DoesNotContain(
            arguments,
            argument => argument.Contains("HOME=/workspace", StringComparison.Ordinal));
        Assert.DoesNotContain(arguments, argument => argument.Contains("cp -a /app", StringComparison.Ordinal));
        Assert.DoesNotContain(arguments, argument => argument.Contains("npm install", StringComparison.Ordinal));
        Assert.Contains(
            arguments,
            argument => argument.Contains(
                "PATH=/opt/wharf/copilot/node_modules/.bin:$PATH",
                StringComparison.Ordinal));
    }

    [Fact]
    public void AttachesLeadingDashPromptToOption()
    {
        string argument = RunService.BuildPromptArgument("- Update the display property.");

        Assert.Equal("--prompt=- Update the display property.", argument);
    }

    [Fact]
    public void VerifiesEveryNonEmptyPatch()
    {
        Assert.True(RunService.ShouldRunVerifier("diff --git a/file b/file"));
        Assert.False(RunService.ShouldRunVerifier(""));
        Assert.False(RunService.ShouldRunVerifier(null));
    }

    [Fact]
    public async Task PatchIncludesCommittedUncommittedAndNewFiles()
    {
        using TemporaryDirectory workspace = new();
        RunGit(workspace.Path, "init");
        RunGit(workspace.Path, "config", "user.email", "test@example.com");
        RunGit(workspace.Path, "config", "user.name", "Test User");
        File.WriteAllText(Path.Combine(workspace.Path, "tracked.txt"), "base\n");
        RunGit(workspace.Path, "add", "tracked.txt");
        RunGit(workspace.Path, "commit", "-m", "base");
        string baseCommit = RunGit(workspace.Path, "rev-parse", "HEAD").Trim();

        File.WriteAllText(Path.Combine(workspace.Path, "tracked.txt"), "committed\n");
        RunGit(workspace.Path, "add", "tracked.txt");
        RunGit(workspace.Path, "commit", "-m", "agent commit");
        File.AppendAllText(Path.Combine(workspace.Path, "tracked.txt"), "uncommitted\n");
        File.WriteAllText(Path.Combine(workspace.Path, "new-file.txt"), "new\n");
        Directory.CreateDirectory(Path.Combine(workspace.Path, ".home"));
        File.WriteAllText(Path.Combine(workspace.Path, ".home", "runtime.txt"), "exclude\n");

        string patch = await DockerAgentRunner.ReadPatchAsync(
            workspace.Path,
            baseCommit,
            CancellationToken.None);

        Assert.Contains("committed", patch);
        Assert.Contains("uncommitted", patch);
        Assert.Contains("new-file.txt", patch);
        Assert.DoesNotContain("runtime.txt", patch);
    }

    [Fact]
    public async Task RetriesCopilotInternalServerFailureWithSeparateEvidence()
    {
        using TemporaryDirectory source = new();
        using TemporaryDirectory workspace = new();
        using TemporaryDirectory retryWorkspace = new();
        using TemporaryDirectory evidence = new();
        var runner = new SequenceAgentRunner(
            new AgentRunResult(
                1,
                "first",
                "Execution failed: 400 internal server error (Request ID: test)",
                "first trace",
                "first patch",
                TimeSpan.FromSeconds(1),
                Cost: 2m),
            new AgentRunResult(
                0,
                "second",
                "",
                "second trace",
                "second patch",
                TimeSpan.FromSeconds(1),
                Cost: 3m));
        var service = new AgentExecutionService(runner);
        var sink = new RecordingRetrySink();
        int starts = 0;

        AgentExecutionOutcome outcome = await service.ExecuteWithInfrastructureRetryAsync(
            Request(source.Path, workspace.Path) with { AgentStarting = () => starts++ },
            evidence.Path,
            "task-1__attempt",
            1,
            (request, retryNumber, cancellationToken) => Task.FromResult(
                request with { WorkspaceDirectory = retryWorkspace.Path }),
            sink);

        Assert.Equal("completed", outcome.Summary.Status);
        Assert.Equal(retryWorkspace.Path, outcome.Request.WorkspaceDirectory);
        Assert.Equal(5m, outcome.TotalCost);
        Assert.Equal(1, outcome.InfrastructureRetries);
        Assert.Equal(2, starts);
        Assert.Single(sink.Records);
        Assert.Equal("copilot-service", sink.Records[0].Classification);
        string retryDirectory = Assert.Single(
            Directory.GetDirectories(Path.Combine(evidence.Path, "infrastructure-retries")));
        Assert.Equal("first patch", File.ReadAllText(Path.Combine(retryDirectory, "patch.diff")));
        Assert.Equal("second patch", File.ReadAllText(Path.Combine(evidence.Path, "patch.diff")));
    }

    [Fact]
    public void DoesNotRetryInvalidPromptFailure()
    {
        Assert.False(AgentExecutionService.IsRetryableCopilotServiceFailure(
            "error: Invalid command format."));
    }

    [Fact]
    public async Task RetriesCopilotInternalServerFailureWithoutPatch()
    {
        using TemporaryDirectory source = new();
        using TemporaryDirectory workspace = new();
        using TemporaryDirectory retryWorkspace = new();
        using TemporaryDirectory evidence = new();
        var service = new AgentExecutionService(new SequenceAgentRunner(
            new AgentRunResult(
                1,
                "",
                "Execution failed: 400 internal server error",
                "",
                "",
                TimeSpan.Zero),
            new AgentRunResult(
                0,
                "",
                "",
                "",
                "successful retry patch",
                TimeSpan.Zero)));

        AgentExecutionOutcome outcome = await service.ExecuteWithInfrastructureRetryAsync(
            Request(source.Path, workspace.Path),
            evidence.Path,
            "task-1__attempt",
            1,
            (request, retryNumber, cancellationToken) => Task.FromResult(
                request with { WorkspaceDirectory = retryWorkspace.Path }),
            new RecordingRetrySink());

        Assert.Equal("completed", outcome.Summary.Status);
        Assert.Equal(1, outcome.InfrastructureRetries);
    }

    [Fact]
    public void ReportsWorkspaceInitializationFailureWithDockerDiagnostic()
    {
        var result = new DockerProcessResult(
            1,
            "",
            "cp: cannot open '/app/locked': Permission denied");

        AgentExecutionException exception = Assert.Throws<AgentExecutionException>(
            () => DockerAgentWorkspacePreparer.EnsureSuccessful(
                result,
                "agent workspace initialization"));

        Assert.Contains("agent workspace initialization failed", exception.Message);
        Assert.Contains("Permission denied", exception.Message);
    }

    private static void AssertArgumentsContain(
        IReadOnlyList<string> arguments,
        string option,
        string value)
    {
        bool found = Enumerable.Range(0, arguments.Count - 1)
            .Any(index => arguments[index] == option && arguments[index + 1] == value);
        Assert.True(found, $"Missing Docker option {option} {value}");
    }

    private static void AssertNoMountArguments(IReadOnlyList<string> arguments)
    {
        Assert.DoesNotContain("--mount", arguments);
        Assert.DoesNotContain("--volume", arguments);
        Assert.DoesNotContain("-v", arguments);
    }

    private static string RunGit(string workspace, params string[] arguments)
    {
        var startInfo = new System.Diagnostics.ProcessStartInfo("git")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        startInfo.ArgumentList.Add("-C");
        startInfo.ArgumentList.Add(workspace);
        foreach (string argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        using System.Diagnostics.Process process =
            System.Diagnostics.Process.Start(startInfo)!;
        string output = process.StandardOutput.ReadToEnd();
        string error = process.StandardError.ReadToEnd();
        process.WaitForExit();
        Assert.True(process.ExitCode == 0, error);
        return output;
    }

    private static AgentExecutionRequest Request(
        string source,
        string workspace,
        IReadOnlyList<string>? hidden = null) =>
        new(
            "task-1",
            "agent:1",
            source,
            workspace,
            "wharf-agent",
            new CopilotInvocation(
                "copilot",
                ["--model", "test"],
                new Dictionary<string, string>(),
                false,
                "1.2.3",
                "1.2.3",
                "test",
                "medium",
                "medium",
                [],
                []),
            hidden ?? []);

    private sealed class FakeAgentRunner(AgentRunResult result) : IAgentRunner
    {
        public Task<AgentRunResult> RunAsync(
            AgentExecutionRequest request,
            CancellationToken cancellationToken) =>
            Task.FromResult(result);
    }

    private sealed class SequenceAgentRunner(params AgentRunResult[] results) : IAgentRunner
    {
        private readonly Queue<AgentRunResult> remaining = new(results);

        public Task<AgentRunResult> RunAsync(
            AgentExecutionRequest request,
            CancellationToken cancellationToken) =>
            Task.FromResult(remaining.Dequeue());
    }

    private sealed class RecordingRetrySink : IInfrastructureRetrySink
    {
        public List<InfrastructureRetryEvidence> Records { get; } = [];

        public Task RecordAsync(
            InfrastructureRetryEvidence evidence,
            CancellationToken cancellationToken)
        {
            Records.Add(evidence);
            return Task.CompletedTask;
        }
    }

    private sealed class TemporaryDirectory : IDisposable
    {
        public TemporaryDirectory()
        {
            Path = System.IO.Path.Combine(
                System.IO.Path.GetTempPath(),
                $"wharf-agent-{Guid.NewGuid():N}");
            Directory.CreateDirectory(Path);
        }

        public string Path { get; }

        public void Dispose() => Directory.Delete(Path, recursive: true);
    }
}
