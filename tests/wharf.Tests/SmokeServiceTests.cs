using System.CommandLine;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Wharf;
using Wharf.Command;
using Wharf.Configuration;
using Wharf.Host;
using Wharf.Logging;
using Wharf.Smoke;

namespace Wharf.Tests;

public sealed class SmokeServiceTests
{
    [Fact]
    public void SmokePropagatesOnlyExplicitWharfLocalProviderPolicyToOrdinaryRunConfiguration()
    {
        var environment = RunConfigurationTests.LocalProviderEnvironment();
        environment["COPILOT_PROVIDER_BASE_URL"] = "https://unapproved.example/v1";
        environment["COPILOT_PROVIDER_BEARER_TOKEN"] = "synthetic-unapproved-secret";
        environment["COPILOT_OFFLINE"] = "false";
        RunConfiguration smoke = SmokeService.ResolveConfiguration("jobs",
            cliVersion: "1.0.119", environment: environment, defaults: new UserConfiguration());
        RunConfiguration run = RunConfigurationResolver.Resolve(null,
            new(CliVersion: "1.0.119", K: 1, N: 1, P: 1), environment);
        Assert.Equal(run.LocalProvider, smoke.LocalProvider);
        Assert.Equal("http://127.0.0.1:8080/v1", smoke.LocalProvider!.Endpoint);
        Assert.True(smoke.LocalProvider.Offline);
        Assert.Equal("qwen-local", smoke.Model);
        Assert.DoesNotContain("synthetic-unapproved-secret", RunConfigurationRenderer.Render(smoke, "json"));
    }

    [Fact]
    public void RawCopilotEnvironmentDoesNotOptSmokeIntoLocalProvider()
    {
        RunConfiguration configuration = SmokeService.ResolveConfiguration("jobs",
            environment: new Dictionary<string, string?>
            {
                ["COPILOT_PROVIDER_BASE_URL"] = "http://127.0.0.1:8080/v1",
                ["COPILOT_OFFLINE"] = "true"
            }, defaults: new UserConfiguration());
        Assert.Null(configuration.LocalProvider);
        Assert.Equal("hydrafusion", configuration.Model);
    }

    [Fact]
    public void SmokeRejectsIncompleteLocalPolicyBeforeCreatingOutput()
    {
        string output = $"local-smoke-invalid-{Guid.NewGuid():N}";
        Assert.Throws<RunConfigurationException>(() => SmokeService.ResolveConfiguration(output,
            cliVersion: "1.0.119",
            environment: new Dictionary<string, string?> { ["WHARF_LOCAL_PROVIDER_NAME"] = "local" },
            defaults: new UserConfiguration()));
        Assert.False(Directory.Exists(output));
    }

    [Fact]
    public void SmokeKeepsSingleTrialConcurrencyAndUsesOperationalDefaults()
    {
        RunConfiguration configuration = SmokeService.ResolveConfiguration(
            Path.GetTempPath(), environment: new Dictionary<string, string?>(),
            defaults: new UserConfiguration(K: 4, N: 32, P: 12,
                Timeouts: new PhaseTimeouts(AgentSeconds: 123),
                Retries: new RetryPolicy(MaxAttempts: 2), RetainWorkspaces: true));
        Assert.Equal(1, configuration.K);
        Assert.Equal(1, configuration.N);
        Assert.Equal(1, configuration.P);
        Assert.Equal(123, configuration.Timeouts.AgentSeconds);
        Assert.Equal(2, configuration.Retries.MaxAttempts);
        Assert.True(configuration.RetainWorkspaces);
    }

    [Theory]
    [InlineData("run", "1.2.3")]
    [InlineData("smoke", "1.2.3")]
    [InlineData("prebuild", "1.2.3")]
    [InlineData("run", "latest")]
    [InlineData("smoke", "latest")]
    [InlineData("prebuild", "latest")]
    public void CommandsAcceptCliVersion(string name, string version)
    {
        RootCommand root = CommandTree.Create(new WharfConfiguration());
        var command = root.Subcommands.Single(item => item.Name == name);
        var option = Assert.IsType<Option<string?>>(
            command.Options.Single(item => item.Name == "--cli-version"));
        var parsed = root.Parse([name, "--cli-version", version]);

        Assert.Empty(parsed.Errors);
        Assert.Equal(version, parsed.GetValue(option));
    }

    [Theory]
    [InlineData("smoke", "--model", "--effort")]
    [InlineData("smoke", "-m", "-e")]
    [InlineData("run", "--model", "--effort")]
    [InlineData("run", "-m", "-e")]
    public void CommandsAcceptModelAndEffort(string name, string modelFlag, string effortFlag)
    {
        RootCommand root = CommandTree.Create(new WharfConfiguration());
        var command = root.Subcommands.Single(item => item.Name == name);
        var model = Assert.IsType<Option<string?>>(
            command.Options.Single(item => item.Name == "--model"));
        var effort = Assert.IsType<Option<string?>>(
            command.Options.Single(item => item.Name == "--effort"));
        var parsed = root.Parse([name, modelFlag, "custom-model", effortFlag, "high"]);

        Assert.Empty(parsed.Errors);
        Assert.Equal("custom-model", parsed.GetValue(model));
        Assert.Equal("high", parsed.GetValue(effort));
    }

    [Theory]
    [InlineData("copilot")]
    [InlineData("claude")]
    [InlineData("codex")]
    public void ExplicitModelAndEffortOverrideEnvironment(string cli)
    {
        RunConfiguration configuration = SmokeService.ResolveConfiguration(
            Path.GetTempPath(), cli, "custom-model", "max",
            environment: new Dictionary<string, string?>
            {
                ["MODEL"] = "short-environment-model",
                ["WHARF_MODEL"] = "environment-model",
                ["WHARF_EFFORT"] = "low"
            }, defaults: new UserConfiguration());

        Assert.Equal("custom-model", configuration.Model);
        Assert.Equal("max", configuration.Effort);
        Assert.Equal(Path.GetTempPath(), configuration.OutputDirectory);
    }

    [Theory]
    [InlineData("copilot", "1.0.108")]
    [InlineData("claude", "2.1.241")]
    [InlineData("codex", "0.169.0")]
    public void SmokeUsesSelectedProviderVersionPin(string cli, string version)
    {
        RunConfiguration configuration = SmokeService.ResolveConfiguration(
            "jobs", cli, cliVersion: version,
            environment: new Dictionary<string, string?>(), defaults: new UserConfiguration());

        Assert.Equal(version, configuration.CliVersion);
    }

    [Fact]
    public void OmittedFlagsPreserveEnvironmentModelAndEffort()
    {
        RunConfiguration configuration = SmokeService.ResolveConfiguration(
            "jobs", environment: new Dictionary<string, string?>
            {
                ["WHARF_MODEL"] = "environment-model",
                ["WHARF_EFFORT"] = "high"
            }, defaults: new UserConfiguration());

        Assert.Equal("environment-model", configuration.Model);
        Assert.Equal("high", configuration.Effort);
    }

    [Theory]
    [InlineData("copilot", "hydrafusion")]
    [InlineData("claude", "claude-sonnet-5-5")]
    [InlineData("codex", "gpt-6-luna")]
    public void OmittedFlagsPreserveProviderDefaults(string cli, string model)
    {
        RunConfiguration configuration = SmokeService.ResolveConfiguration(
            "jobs", cli, environment: new Dictionary<string, string?>(), defaults: new UserConfiguration());

        Assert.Equal(model, configuration.Model);
        Assert.Equal("default", configuration.Effort);
    }

    [Fact]
    public void UnsupportedEffortFailsBeforeExecution()
    {
        RunConfigurationException exception = Assert.Throws<RunConfigurationException>(() =>
            SmokeService.ResolveConfiguration("jobs", effort: "invalid",
                environment: new Dictionary<string, string?>(), defaults: new UserConfiguration()));

        Assert.Contains("unsupported effort: invalid", exception.Message);
    }

    [Theory]
    [InlineData(null, "smoke-dotnet")]
    [InlineData("smoke-go", "smoke-go")]
    public void SelectsSmokeTaskBeforeReportingHostQualificationFailure(string? include, string expectedTask)
    {
        string directory = Path.Combine(Path.GetTempPath(), "wharf-smoke-" + Guid.NewGuid().ToString("N"));
        try
        {
            HostCheckReport host = new([
                new HostCheck("platform", true, true, "supported"),
                new HostCheck("docker", false, false, "daemon unavailable")
            ]);
            using WharfLogger logger = WharfLogger.Create(new());
            SmokeResult result = new SmokeService().Run(
                Path.Combine(FindRepositoryRoot(), "smoke", "smoke-tasks"),
                directory,
                host,
                logger,
                include);

            Assert.Equal("qualification-blocked", result.Status);
            Assert.Equal(4, result.ExitCode);
            Assert.Equal(expectedTask, result.TaskId);
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void RejectsUnknownSmokeTask()
    {
        using WharfLogger logger = WharfLogger.Create(new());
        var exception = Assert.Throws<SmokeException>(() => new SmokeService().Run(
            Path.Combine(FindRepositoryRoot(), "smoke", "smoke-tasks"),
            Path.GetTempPath(), new HostCheckReport([]), logger, "missing"));

        Assert.Contains("smoke task include did not match a task: missing", exception.Message);
    }

    [Fact]
    public void SmokeCommandDefaultsToLocalTaskAndJobDirectories()
    {
        RootCommand root = CommandTree.Create(new WharfConfiguration());
        var command = root.Subcommands.Single(item => item.Name == "smoke");
        var tasks = Assert.IsType<Option<string>>(command.Options.Single(item => item.Name == "--tasks"));
        var output = Assert.IsType<Option<string>>(command.Options.Single(item => item.Name == "--output-directory"));
        var parsed = root.Parse(["smoke"]);

        Assert.Empty(parsed.Errors);
        Assert.Equal(Path.Combine(Directory.GetCurrentDirectory(), "smoke-tasks"), parsed.GetValue(tasks));
        Assert.Equal(Path.Combine(Directory.GetCurrentDirectory(), "jobs"), parsed.GetValue(output));
    }

    [Fact]
    public void SmokeRejectsDisabledKubernetesContext()
    {
        RootCommand root = CommandTree.Create(new WharfConfiguration());
        var parsed = root.Parse(["smoke", "--kube-context", "context with spaces;echo unsafe",
            "--tasks", "smoke/smoke-tasks", "--include", "smoke-dotnet", "--cli-version", "1.0.117", "--json"]);
        Assert.Contains(parsed.Errors, error => error.Message.Contains("--kube-context"));
        Assert.DoesNotContain(root.Subcommands.Single(item => item.Name == "smoke").Options,
            option => option.Name == "--kube-context");
    }

    [Fact]
    public async Task DisabledKubernetesContextDoesNotStartExecution()
    {
        var result = await InvokeKubernetesProbe(0,
            "smoke", "--kube-context", "wharf", "--allow-unsupported-host");

        Assert.Equal(1, result.ExitCode);
        Assert.Contains("--kube-context", result.Error);
        Assert.DoesNotContain("argument:<", result.Output);
    }

    [Fact]
    public async Task DisabledKubernetesContextRejectsEmptyValue()
    {
        var result = await InvokeKubernetesProbe(0, "smoke", "--kube-context", "");

        Assert.NotEqual(0, result.ExitCode);
        Assert.DoesNotContain("argument:<", result.Output);
    }

    [Fact]
    public async Task SmokeHelpDoesNotAdvertiseKubernetesContext()
    {
        var result = await InvokeKubernetesProbe(0, "smoke", "--help");

        Assert.Equal(0, result.ExitCode);
        Assert.DoesNotContain("--kube-context", result.Output);
    }

    [Fact]
    public void RejectsMissingSmokeTaskDirectory()
    {
        using WharfLogger logger = WharfLogger.Create(new());
        HostCheckReport host = new([]);

        Assert.Throws<SmokeException>(() => new SmokeService().Run(
            Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")),
            Path.GetTempPath(),
            host,
            logger));
    }

    private static string FindRepositoryRoot()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null &&
               !Directory.Exists(Path.Combine(directory.FullName, "smoke", "smoke-tasks")))
            directory = directory.Parent;
        return directory?.FullName ?? throw new DirectoryNotFoundException("repository root not found");
    }

    private static async Task<(int ExitCode, string Output, string Error)> InvokeKubernetesProbe(
        int? kubectlExitCode, params string[] arguments)
    {
        string home = Path.Combine(Path.GetTempPath(), $"wharf-kube-probe-{Guid.NewGuid():N}");
        Directory.CreateDirectory(home);
        try
        {
            if (kubectlExitCode is not null)
            {
                string kubectl = Path.Combine(home, "kubectl");
                File.WriteAllText(kubectl, $"""
                    #!/bin/sh
                    printf 'argument:<%s>\n' "$@"
                    printf 'kubeconfig:<%s>\n' "$KUBECONFIG"
                    printf 'fake kubectl diagnostic\n' >&2
                    exit {kubectlExitCode}
                    """);
                if (!OperatingSystem.IsWindows())
                    File.SetUnixFileMode(kubectl, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }

            string dotnet = Path.GetFullPath(Path.Combine(
                RuntimeEnvironment.GetRuntimeDirectory(), "..", "..", "..", "dotnet"));
            using var process = new Process
            {
                StartInfo = new ProcessStartInfo(dotnet)
                {
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    WorkingDirectory = home
                }
            };
            process.StartInfo.Environment["HOME"] = home;
            process.StartInfo.Environment["PATH"] = home;
            process.StartInfo.Environment["KUBECONFIG"] = "test-kubeconfig";
            process.StartInfo.Environment["WHARF_CONTAINER_CPUS"] = "obsolete";
            process.StartInfo.ArgumentList.Add(typeof(WharfApp).Assembly.Location);
            foreach (string argument in arguments)
                process.StartInfo.ArgumentList.Add(argument);
            Assert.True(process.Start());
            Task<string> output = process.StandardOutput.ReadToEndAsync();
            Task<string> error = process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync();
            Assert.False(Directory.Exists(Path.Combine(home, "jobs")));
            return (process.ExitCode, await output, await error);
        }
        finally
        {
            Directory.Delete(home, recursive: true);
        }
    }
}
