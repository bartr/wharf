using System.Text.Json;
using System.Text.Json.Nodes;
using Wharf.Configuration;
using Wharf.Recovery;
using Wharf.Tasks;
using Wharf.Copilot;
using Wharf.Run;

namespace Wharf.Tests;

public sealed class RetainedRunResumePlannerTests : IDisposable
{
    [Fact]
    public async Task LocalProviderRoundTripsWithoutSecretsAndResumeBatchIgnoreCurrentDefaults()
    {
        var provider = new CopilotLocalProvider(
            "retained-local", "http://172.18.0.1:8080/v1", "retained-qwen", 24000, 4096,
            RelayUpstream: "http://127.0.0.1:18080/v1", RelaySubnet: "172.18.0.0/29");
        RetainedRunFixture fixture = CreateRun(k: 1, effort: "default",
            version: "1.0.119", localProvider: provider);
        string metadata = File.ReadAllText(Path.Combine(fixture.RunDirectory, RetainedRunMetadataStore.FileName));
        Assert.DoesNotContain("should-not-persist", metadata);
        Assert.Equal(provider, RetainedRunMetadataStore.Read(fixture.RunDirectory)!.Configuration.LocalProvider);

        var environment = RunConfigurationTests.LocalProviderEnvironment();
        RunConfiguration current = RunConfigurationResolver.Resolve(null,
            new(CliVersion: "1.0.119"), environment);
        Assert.NotEqual(provider, current.LocalProvider);
        Assert.Equal(provider, new RetainedRunResumePlanner().Plan(fixture.RunDirectory).Configuration.LocalProvider);
        Assert.Equal(provider, BatchRunPlanning.Plan(fixture.RunDirectory, 1).Configuration.LocalProvider);
        var resumed = await WharfAppTests.InvokeWithUserConfig("""{"unknown":true}""",
            "resume", "--run-directory", fixture.RunDirectory, "--dry-run");
        var batch = await WharfAppTests.InvokeWithUserConfig("""{"unknown":true}""",
            "run", "--run-directory", fixture.RunDirectory, "-b", "1", "--dry-run");
        Assert.Equal(0, resumed.ExitCode);
        Assert.Equal(0, batch.ExitCode);
        Assert.Contains("local-provider=retained-local offline=true (retained policy)", resumed.Output);
        Assert.Contains("local-provider=retained-local offline=true (retained policy)", batch.Output);
    }

    [Fact]
    public void ResumeRejectsModifiedOnlineLocalProviderPolicyWithoutRewritingIt()
    {
        RetainedRunFixture fixture = CreateRun(k: 1, effort: "default", version: "1.0.119",
            localProvider: new("local", "http://127.0.0.1:8080/v1", "qwen", 24000, 4096));
        string path = Path.Combine(fixture.RunDirectory, RetainedRunMetadataStore.FileName);
        JsonNode metadata = JsonNode.Parse(File.ReadAllText(path))!;
        metadata["configuration"]!["localProvider"]!["offline"] = false;
        string modified = metadata.ToJsonString();
        File.WriteAllText(path, modified);
        Assert.Throws<RecoveryException>(() => new RetainedRunResumePlanner().Plan(fixture.RunDirectory));
        Assert.Equal(modified, File.ReadAllText(path));
    }

    [Fact]
    public async Task ResumeAndBatchPreviewIgnoreInvalidCurrentUserConfig()
    {
        RetainedRunFixture fixture = CreateRun(k: 1);
        const string invalid = """{"unknown":true}""";
        var resume = await WharfAppTests.InvokeWithUserConfig(invalid,
            "resume", "--run-directory", fixture.RunDirectory, "--dry-run");
        Assert.Equal(0, resume.ExitCode);
        Assert.Contains("1.0.95", resume.Output);
        var batch = await WharfAppTests.InvokeWithUserConfig(invalid,
            "run", "--run-directory", fixture.RunDirectory, "-b", "1", "--dry-run");
        Assert.Equal(0, batch.ExitCode);
        Assert.Contains("1.0.95", batch.Output);
        Assert.DoesNotContain("user configuration", resume.Error);
        Assert.DoesNotContain("user configuration", batch.Error);
    }

    [Theory]
    [InlineData("claude")]
    [InlineData("codex")]
    public void ResumeRestoresRetainedCliAndRejectsMismatchedArm(string cli)
    {
        RetainedRunFixture fixture = CreateRun(k: 1, cli: cli);
        RetainedResumePlan plan = new RetainedRunResumePlanner().Plan(fixture.RunDirectory);
        Assert.Equal(cli, plan.Configuration.Cli);
        string metadataPath = Path.Combine(fixture.RunDirectory, RetainedRunMetadataStore.FileName);
        JsonNode metadata = JsonNode.Parse(File.ReadAllText(metadataPath))!;
        metadata["configuration"]!["cli"] = "copilot";
        File.WriteAllText(metadataPath, metadata.ToJsonString());
        Assert.Throws<RecoveryException>(() => new RetainedRunResumePlanner().Plan(fixture.RunDirectory));
    }

    [Fact]
    public void LegacyRunPlanWithoutCliRestoresCopilot()
    {
        RetainedRunFixture fixture = CreateRun(k: 1);
        string path = Path.Combine(fixture.RunDirectory, RetainedRunMetadataStore.FileName);
        JsonNode metadata = JsonNode.Parse(File.ReadAllText(path))!;
        Assert.True(metadata["configuration"]!.AsObject().Remove("cli"));
        File.WriteAllText(path, metadata.ToJsonString());
        Assert.Equal("copilot",
            new RetainedRunResumePlanner().Plan(fixture.RunDirectory).Configuration.Cli);
    }

    [Fact]
    public void BaselineResumeRestoresModeWithoutRequiringACopilotJobName()
    {
        RetainedRunFixture fixture = CreateRun(k: 2, selectedTaskCount: 1, noOp: true);
        RetainedResumePlan plan = new RetainedRunResumePlanner().Plan(fixture.RunDirectory);
        Assert.True(plan.Configuration.NoOp);
        Assert.False(plan.Configuration.Oracle);
        Assert.Equal(2, plan.Attempts.Count);
        Assert.Equal("test-model", plan.Model);
        Assert.Equal("1.0.95", plan.CliVersion);
    }

    private static string FixtureRoot =>
        Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../fixtures/harbor"));

    private readonly string temporaryRoot = Path.Combine(
        Path.GetTempPath(),
        $"wharf-retained-resume-{Guid.NewGuid():N}");

    public void Dispose() => Directory.Delete(temporaryRoot, recursive: true);

    [Fact]
    public void GivenChangedTaskChecksum_WhenPlanning_RejectsRetainedIdentity()
    {
        RetainedRunFixture fixture = CreateRun(k: 1);
        HarborTask changed = fixture.Tasks[0];
        Directory.CreateDirectory(Path.Combine(
            fixture.RunDirectory,
            $"{changed.TaskId}__deadbeef"));

        RecoveryException exception = Assert.Throws<RecoveryException>(
            () => new RetainedRunResumePlanner().Plan(
                fixture.RunDirectory,
                FixtureRoot));

        Assert.Contains("checksum mismatch", exception.Message);
    }

    [Fact]
    public void GivenPartialAgentEvidence_WhenPlanning_PreservesRetryAndAllCosts()
    {
        RetainedRunFixture fixture = CreateRun(k: 2);
        TaskAttempt pending = fixture.Attempts[^1];
        CompleteAllExcept(fixture, pending);
        string trialDirectory = Path.Combine(
            fixture.RunDirectory,
            RetainedRunResumePlanner.TrialDirectoryName(pending, fixture.K));
        Directory.CreateDirectory(Path.Combine(
            trialDirectory,
            "trial-retries",
            "retry-1"));
        WriteJson(
            Path.Combine(trialDirectory, "trial-retries", "retry-1", "result.json"),
            new { totalCost = 2.5m });
        Directory.CreateDirectory(Path.Combine(
            trialDirectory,
            "agent",
            "infrastructure-retries",
            "retry-a"));
        WriteJson(
            Path.Combine(trialDirectory, "agent", "result.json"),
            new { cost = 1.25m });
        WriteJson(
            Path.Combine(
                trialDirectory,
                "agent",
                "infrastructure-retries",
                "retry-a",
                "result.json"),
            new { cost = 0.5m });

        RetainedResumePlan plan = new RetainedRunResumePlanner().Plan(
            fixture.RunDirectory,
            FixtureRoot);

        RetainedResumeAttempt resumed = Assert.Single(plan.Attempts);
        Assert.Equal(1, resumed.TrialRetry);
        Assert.Equal(4.25m, resumed.TotalCost);
    }

    [Fact]
    public void GivenRetainedRun_WhenPlanning_SelectsOnlyMissingAttempts()
    {
        RetainedRunFixture fixture = CreateRun(k: 2);
        TaskAttempt pending = fixture.Attempts[^1];
        CompleteAllExcept(fixture, pending);

        RetainedResumePlan plan = new RetainedRunResumePlanner().Plan(
            fixture.RunDirectory,
            FixtureRoot,
            n: 8,
            p: 12);

        RetainedResumeAttempt resumed = Assert.Single(plan.Attempts);
        Assert.Equal(pending.AttemptId, resumed.Attempt.AttemptId);
        Assert.Equal(fixture.Attempts.Count - 1, plan.CompletedCount);
        Assert.Equal(8, plan.N);
        Assert.Equal(8, plan.P);
        Assert.Equal("test-model", plan.Model);
        Assert.Equal("max", plan.Effort);
        Assert.Equal("1.0.95", plan.CliVersion);
    }

    [Fact]
    public void GivenDefaultEffortRun_WhenPlanning_PreservesDefaultEffort()
    {
        RetainedRunFixture fixture = CreateRun(k: 1, effort: "default");

        RetainedResumePlan plan = new RetainedRunResumePlanner().Plan(
            fixture.RunDirectory,
            FixtureRoot);

        Assert.Equal("default", plan.Effort);
    }

    [Fact]
    public void GivenFilteredRun_WhenPlanning_RestoresOnlySelectedTasks()
    {
        RetainedRunFixture fixture = CreateRun(k: 2, selectedTaskCount: 1);

        RetainedResumePlan plan = new RetainedRunResumePlanner().Plan(
            fixture.RunDirectory,
            FixtureRoot);

        Assert.Equal(2, plan.Attempts.Count);
        Assert.All(
            plan.Attempts,
            attempt => Assert.Equal(
                fixture.Tasks.Single().TaskId,
                attempt.Attempt.Task.TaskId));
    }

    [Fact]
    public void GivenRetainedMetadata_WhenPlanning_PreservesEffectivePolicyWithoutSecrets()
    {
        RetainedRunFixture fixture = CreateRun(k: 1);

        RetainedResumePlan plan = new RetainedRunResumePlanner().Plan(
            fixture.RunDirectory,
            FixtureRoot);
        string metadata = File.ReadAllText(Path.Combine(
            fixture.RunDirectory,
            RetainedRunMetadataStore.FileName));

        Assert.Equal(321, plan.Configuration.Timeouts.AgentSeconds);
        Assert.Equal(3, plan.Configuration.Retries.MaxAttempts);
        Assert.True(plan.Configuration.RetainWorkspaces);
        Assert.DoesNotContain("should-not-persist", metadata);
        Assert.Null(plan.Configuration.Credentials.Token);
    }

    [Fact]
    public void GivenLegacyMetadataWithCpuPolicy_WhenPlanning_IgnoresItWithoutRewritingEvidence()
    {
        RetainedRunFixture fixture = CreateRun(k: 1);
        string path = Path.Combine(fixture.RunDirectory, RetainedRunMetadataStore.FileName);
        JsonNode metadata = JsonNode.Parse(File.ReadAllText(path))!;
        metadata["configuration"]!["containerCpus"] = 3;
        string legacy = metadata.ToJsonString();
        File.WriteAllText(path, legacy);

        RetainedResumePlan plan = new RetainedRunResumePlanner().Plan(
            fixture.RunDirectory, FixtureRoot);

        Assert.Equal(321, plan.Configuration.Timeouts.AgentSeconds);
        Assert.True(plan.Configuration.RetainWorkspaces);
        Assert.DoesNotContain("containerCpus", RunConfigurationRenderer.Render(plan.Configuration, "json"));
        Assert.Equal(legacy, File.ReadAllText(path));
    }

    [Fact]
    public void GivenMalformedTerminalResult_WhenPlanning_ArchivesAndRerunsAttempt()
    {
        RetainedRunFixture fixture = CreateRun(k: 1, selectedTaskCount: 1);
        TaskAttempt attempt = fixture.Attempts.Single();
        string trialDirectory = Path.Combine(
            fixture.RunDirectory,
            RetainedRunResumePlanner.TrialDirectoryName(attempt, fixture.K));
        Directory.CreateDirectory(trialDirectory);
        File.WriteAllText(Path.Combine(trialDirectory, "result.json"), "{");

        RetainedResumePlan plan = new RetainedRunResumePlanner().Plan(
            fixture.RunDirectory,
            FixtureRoot);

        RetainedResumeAttempt resumed = Assert.Single(plan.Attempts);
        Assert.True(resumed.HasInvalidTerminalResult);
        Assert.Equal(0, plan.CompletedCount);
        Assert.True(File.Exists(Path.Combine(trialDirectory, "result.json")));
        Assert.False(Directory.Exists(Path.Combine(
            trialDirectory,
            "resume-history")));
    }

    private static void CompleteAllExcept(
        RetainedRunFixture fixture,
        TaskAttempt pending)
    {
        foreach (TaskAttempt attempt in fixture.Attempts.Where(
                     attempt => attempt.AttemptId != pending.AttemptId))
        {
            string trialDirectory = Path.Combine(
                fixture.RunDirectory,
                RetainedRunResumePlanner.TrialDirectoryName(attempt, fixture.K));
            Directory.CreateDirectory(trialDirectory);
            WriteJson(
                Path.Combine(trialDirectory, "result.json"),
                new
                {
                    status = "passed",
                    taskRoot = FixtureRoot,
                    taskId = attempt.Task.TaskId,
                    attempt = attempt.AttemptNumber
                });
        }
    }

    [Fact]
    public void GivenTrialEvidence_WhenArchiving_PreservesRetryDirectories()
    {
        Directory.CreateDirectory(temporaryRoot);
        string trialDirectory = Path.Combine(temporaryRoot, "trial");
        Directory.CreateDirectory(Path.Combine(trialDirectory, "agent"));
        Directory.CreateDirectory(Path.Combine(trialDirectory, "trial-retries", "retry-1"));
        Directory.CreateDirectory(Path.Combine(trialDirectory, "verifier-retries", "retry-1"));
        File.WriteAllText(Path.Combine(trialDirectory, "artifacts.txt"), "partial");

        string archived = ResumeEvidenceArchiver.Archive(trialDirectory);

        Assert.True(Directory.Exists(Path.Combine(archived, "agent")));
        Assert.True(File.Exists(Path.Combine(archived, "artifacts.txt")));
        Assert.True(Directory.Exists(Path.Combine(trialDirectory, "trial-retries", "retry-1")));
        Assert.True(Directory.Exists(Path.Combine(trialDirectory, "verifier-retries", "retry-1")));
    }

    private RetainedRunFixture CreateRun(
        int k,
        string effort = "max",
        int? selectedTaskCount = null,
        bool noOp = false,
        string cli = "copilot",
        string version = "1.0.95",
        CopilotLocalProvider? localProvider = null)
    {
        string runDirectory = Path.Combine(
            temporaryRoot,
            noOp ? "baseline-no-op" : $"{cli}-test-model-{effort}-{version}",
            "all-1");
        Directory.CreateDirectory(runDirectory);
        IReadOnlyList<HarborTask> loadedTasks =
            new HarborTaskLoader().Load(FixtureRoot);
        IReadOnlyList<HarborTask> tasks = selectedTaskCount.HasValue
            ? loadedTasks.Take(selectedTaskCount.Value).ToArray()
            : loadedTasks;
        IReadOnlyList<TaskAttempt> attempts = TaskSelector.ExpandAttempts(tasks, k);
        var configuration = new RunConfiguration(
            k,
            4,
            2,
            new PhaseTimeouts(AgentSeconds: 321),
            new RetryPolicy(MaxAttempts: 3, BackoffSeconds: 7),
            "text",
            "jobs",
            "test-model",
            effort,
            version,
            [],
            [],
            30,
            true,
            "default",
            new SecretSettings(Token: "should-not-persist"),
            NoOp: noOp,
            Cli: cli,
            LocalProvider: localProvider);
        WriteJson(
            Path.Combine(runDirectory, "run.jsonl"),
            new
            {
                message =
                    $"plan tasks={tasks.Count} attempts={k} runs={attempts.Count} " +
                    "task-concurrency=4 preparation-concurrency=2 " +
                    "admission-order=longest-first"
            });
        RetainedRunMetadataStore.Write(
            runDirectory,
            FixtureRoot,
            configuration,
            tasks);
        return new RetainedRunFixture(runDirectory, k, tasks, attempts);
    }

    private static void WriteJson(string path, object value)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, JsonSerializer.Serialize(value));
    }

    private sealed record RetainedRunFixture(
        string RunDirectory,
        int K,
        IReadOnlyList<HarborTask> Tasks,
        IReadOnlyList<TaskAttempt> Attempts);
}
