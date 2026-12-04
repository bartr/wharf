using Wharf.Run;
using Wharf.Configuration;
using Wharf.Copilot;
using Wharf.Recovery;
using Wharf.Tasks;
using Wharf.Agent;
using Wharf.Image;
using Wharf.Logging;

namespace Wharf.Tests;

public sealed class RunServiceTests
{
    [Fact]
    public void LocalProviderCredentialNeverFallsBackToConfiguredGithubToken()
    {
        var (source, value) = RunService.ResolveCredential(
            new SecretSettings(Token: "synthetic-github-token"), localProvider: true);
        Assert.Equal(CopilotCredentialSourceKind.File, source.Kind);
        Assert.Equal("~/.wharf/copilot-local-provider", source.Reference);
        Assert.Null(value);
    }

    [Theory]
    [InlineData("all")]
    [InlineData("smoke")]
    public void UnvalidatedRelayBlocksLocalExecutionBeforeAnySideEffects(string prefix)
    {
        string output = Path.Combine(Path.GetTempPath(), $"wharf-local-gate-{Guid.NewGuid():N}");
        RunConfiguration configuration = RunConfigurationResolver.Resolve(null,
            new(CliVersion: "1.0.119"), RunConfigurationTests.LocalProviderEnvironment());
        var images = new UnexpectedImages();
        var runner = new UnexpectedAgent();
        using WharfLogger logger = WharfLogger.CreateDeferred(new WharfConfiguration(Quiet: true));
        var service = new RunService(imagePreparer: images, agentExecution: new AgentExecutionService(runner));
        string taskRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../fixtures/harbor"));
        Assert.Contains("source-restricted relay", Assert.Throws<RunException>(() =>
            service.Execute(taskRoot, output, configuration, logger, attemptPrefix: prefix)).Message);
        Assert.False(Directory.Exists(output));
        Assert.Null(logger.JsonlPath);
        Assert.Equal(0, images.Calls);
        Assert.Equal(0, runner.Calls);
    }

    [Fact]
    public void LocalResumeCannotBypassGateWithHostedConfiguration()
    {
        string root = Path.Combine(Path.GetTempPath(), $"wharf-local-resume-gate-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            string taskRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../fixtures/harbor"));
            var tasks = new HarborTaskLoader().Load(taskRoot);
            RunConfiguration local = RunConfigurationResolver.Resolve(null,
                new(CliVersion: "1.0.119"), RunConfigurationTests.LocalProviderEnvironment());
            RetainedRunMetadataStore.Write(root, taskRoot, local, tasks);
            RunConfiguration hosted = RunConfigurationResolver.Resolve(null, new(), new Dictionary<string, string?>());
            string output = Path.Combine(root, "jobs");
            using WharfLogger logger = WharfLogger.CreateDeferred(new WharfConfiguration(Quiet: true));
            Assert.Contains("source-restricted relay", Assert.Throws<RunException>(() =>
                new RunService().Execute(taskRoot, output, hosted, logger,
                    resume: new RunResumeTarget(root, []))).Message);
            Assert.False(Directory.Exists(output));
            Assert.Null(logger.JsonlPath);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void LocalInvocationCannotBypassGateWithHostedConfiguration()
    {
        string output = Path.Combine(Path.GetTempPath(), $"wharf-local-invocation-gate-{Guid.NewGuid():N}");
        string taskRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../fixtures/harbor"));
        RunConfiguration hosted = RunConfigurationResolver.Resolve(null, new(), new Dictionary<string, string?>());
        using WharfLogger logger = WharfLogger.CreateDeferred(new WharfConfiguration(Quiet: true));
        var service = new RunService(invocationFactory: _ => new CopilotInvocation(
            "copilot", [], new Dictionary<string, string>(), false, "1.0.119", "1.0.119",
            "local", "default", "default", [], [],
            LocalProvider: new("local", "http://127.0.0.1:8080/v1", "qwen", 24000, 4096)));
        Assert.Contains("source-restricted relay", Assert.Throws<RunException>(() =>
            service.Execute(taskRoot, output, hosted, logger)).Message);
        Assert.False(Directory.Exists(output));
        Assert.Null(logger.JsonlPath);
    }

    [Theory]
    [InlineData("all")]
    [InlineData("smoke")]
    public void InvocationSetupFailureStopsBeforeOutputImagesOrAgent(string attemptPrefix)
    {
        string root = Path.Combine(Path.GetTempPath(), $"wharf-auth-preflight-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            string taskRoot = Path.GetFullPath(Path.Combine(
                AppContext.BaseDirectory, "../../../../fixtures/harbor"));
            HarborTask task = new HarborTaskLoader().Load(taskRoot).First();
            string output = Path.Combine(root, "jobs");
            RunConfiguration configuration = RunConfigurationResolver.Resolve(
                null,
                new RunConfigurationOverrides(Cli: "codex", Effort: "invalid"),
                new Dictionary<string, string?>());
            var images = new UnexpectedImages();
            var runner = new UnexpectedAgent();
            var service = new RunService(
                imagePreparer: images,
                agentExecution: new AgentExecutionService(runner));
            using WharfLogger logger = WharfLogger.CreateDeferred(new WharfConfiguration(Quiet: true));

            CopilotAdapterException exception = Assert.Throws<CopilotAdapterException>(() =>
                service.Execute(taskRoot, output, configuration, logger, [task], attemptPrefix));

            Assert.Contains("unsupported native effort", exception.Message);
            Assert.False(Directory.Exists(output));
            Assert.Equal(0, images.Calls);
            Assert.Equal(0, runner.Calls);
            Assert.Null(logger.JsonlPath);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void GivenHydraFusion_WhenBuildingJobDirectoryName_UsesDefaultEffort()
    {
        string result = RunService.BuildJobDirectoryName(
            "hydrafusion",
            "max",
            "latest",
            "1.0.91");

        Assert.Equal("copilot-hydrafusion-default-1.0.91", result);
    }

    [Fact]
    public void GivenSetupFailure_WhenBuildingJobDirectoryName_UsesRequestedVersion()
    {
        string result = RunService.BuildJobDirectoryName(
            "hydrafusion",
            "max",
            "latest",
            null);

        Assert.Equal("copilot-hydrafusion-default-latest", result);
    }

    [Fact]
    public void GivenConfiguredEffort_WhenBuildingJobDirectoryName_UsesConfiguredEffort()
    {
        string result = RunService.BuildJobDirectoryName(
            "mai-code-1.1-flash",
            "medium",
            "latest",
            "1.0.95");

        Assert.Equal("copilot-mai-code-1.1-flash-medium-1.0.95", result);
    }

    [Fact]
    public void ConfiguredTokenReplacesLocalCredentialFile()
    {
        (CopilotCredentialSource source, string? value) =
            RunService.ResolveCredential(new SecretSettings(
                ApiKey: "api-key",
                Token: "token",
                Password: "password"));

        Assert.Equal(CopilotCredentialSourceKind.Environment, source.Kind);
        Assert.Equal("GH_TOKEN", source.Reference);
        Assert.Equal("token", value);
    }

    [Fact]
    public void MissingConfiguredCredentialUsesLocalCredentialFile()
    {
        (CopilotCredentialSource source, string? value) =
            RunService.ResolveCredential(new SecretSettings());

        Assert.Equal(CopilotCredentialSourceKind.File, source.Kind);
        Assert.Equal("~/.wharf/copilot", source.Reference);
        Assert.Null(value);
    }

    [Fact]
    public void ConfiguredTimeoutOverridesTaskAndDefaultValues()
    {
        Assert.Equal(60, RunService.ResolveTimeoutSeconds(60, 120, 180));
        Assert.Equal(120, RunService.ResolveTimeoutSeconds(null, 120, 180));
        Assert.Equal(180, RunService.ResolveTimeoutSeconds(null, null, 180));
    }

    private sealed class UnexpectedImages : IAgentImagePreparer
    {
        public int Calls { get; private set; }

        public Task<string> PrepareAsync(
            HarborTask task,
            string evidenceDirectory,
            string imageName,
            Action<string>? progress = null,
            CancellationToken cancellationToken = default,
            string? copilotVersion = null)
        {
            Calls++;
            throw new InvalidOperationException("image preparation must not start after setup failure");
        }

        public Task RemoveImageAsync(string image, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
    }

    private sealed class UnexpectedAgent : IAgentRunner
    {
        public int Calls { get; private set; }

        public Task<AgentRunResult> RunAsync(
            AgentExecutionRequest request, CancellationToken cancellationToken)
        {
            Calls++;
            throw new InvalidOperationException("agent execution must not start after setup failure");
        }
    }
}
