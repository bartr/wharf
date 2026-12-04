using System.Text.Json;
using Wharf.Configuration;
using Wharf.Copilot;

namespace Wharf.Tests;

public sealed class RunConfigurationTests
{
    [Fact]
    public void LocalProviderIsExplicitAndHostedDefaultsRemainUnchanged()
    {
        RunConfiguration hosted = RunConfigurationResolver.Resolve(
            null, new(), new Dictionary<string, string?>());
        Assert.Null(hosted.LocalProvider);
        Assert.Equal("hydrafusion", hosted.Model);
        RunConfiguration local = RunConfigurationResolver.Resolve(
            null, new(CliVersion: "1.0.119"), LocalProviderEnvironment());
        RunConfigurationValidator.Validate(local);
        Assert.Equal("qwen-local", local.Model);
        Assert.Equal("qwen", local.LocalProvider!.WireModel);
        Assert.True(local.LocalProvider.Offline);
    }

    [Theory]
    [InlineData("WHARF_LOCAL_PROVIDER_URL", null)]
    [InlineData("WHARF_LOCAL_PROVIDER_NAME", "")]
    [InlineData("WHARF_LOCAL_PROVIDER_MAX_PROMPT_TOKENS", "0")]
    [InlineData("WHARF_LOCAL_PROVIDER_MAX_OUTPUT_TOKENS", "not-a-number")]
    public void IncompleteLocalProviderFailsExplicitly(string name, string? value)
    {
        var environment = LocalProviderEnvironment();
        environment[name] = value;
        Assert.Contains(name, Assert.Throws<RunConfigurationException>(() =>
            RunConfigurationResolver.Resolve(null, new(CliVersion: "1.0.119"), environment)).Message);
    }

    [Theory]
    [InlineData("http://0.0.0.0:8080/v1")]
    [InlineData("https://8.8.8.8/v1")]
    [InlineData("https://provider.example/v1")]
    [InlineData("http://user:synthetic-secret@127.0.0.1:8080/v1")]
    [InlineData("http://127.0.0.1:8080/v1?token=synthetic-secret")]
    [InlineData("http://127.0.0.1:8080/v1#synthetic-secret")]
    [InlineData("http://127.0.0.1:0/v1")]
    public void UnsafeLocalEndpointsAreRejectedWithoutEchoingTheirContents(string endpoint)
    {
        RunConfiguration local = RunConfigurationResolver.Resolve(null,
            new(CliVersion: "1.0.119", LocalProvider: new(
                "local", endpoint, "qwen", 24000, 4096)),
            new Dictionary<string, string?>());
        string error = Assert.Throws<RunConfigurationException>(
            () => RunConfigurationValidator.Validate(local)).Message;
        Assert.DoesNotContain("synthetic-secret", error);
    }

    [Theory]
    [InlineData("copilot", "latest", true)]
    [InlineData("copilot", "1.0.120", true)]
    [InlineData("claude", "1.0.119", true)]
    [InlineData("copilot", "1.0.119", false)]
    public void LocalProviderRejectsUnverifiedCliOrOnlinePolicy(string cli, string version, bool offline)
    {
        RunConfiguration local = RunConfigurationResolver.Resolve(null,
            new(Cli: cli, CliVersion: version,
                LocalProvider: new("local", "http://127.0.0.1:8080/v1", "qwen", 24000, 4096, offline)),
            new Dictionary<string, string?>());
        Assert.Throws<RunConfigurationException>(() => RunConfigurationValidator.Validate(local));
    }

    [Fact]
    public void InvalidLocalProviderDryRunCreatesNoOutputDirectory()
    {
        string directory = $"local-provider-invalid-{Guid.NewGuid():N}";
        var environment = LocalProviderEnvironment();
        environment["WHARF_LOCAL_PROVIDER_URL"] = "https://8.8.8.8/v1";
        Assert.Throws<RunConfigurationException>(() => DryRunService.Execute(
            new(CliVersion: "1.0.119", OutputDirectory: directory), "json",
            environment, new UserConfiguration()));
        Assert.False(Directory.Exists(directory));
    }

    [Theory]
    [InlineData("http://8.8.8.8:8080/v1", "10.249.249.0/29")]
    [InlineData("http://user:synthetic-secret@127.0.0.1:8080/v1", "10.249.249.0/29")]
    [InlineData("http://127.0.0.1:8080/v1", "10.249.248.0/29")]
    [InlineData("http://127.0.0.1:8080/v1", "not-a-subnet")]
    [InlineData("http://127.0.0.1:8080/v1", "10.0.0.0/7")]
    [InlineData("http://127.0.0.1:8080/v1", "10.249.249.0/31")]
    public void InvalidRelayPolicyFailsBeforeOutputAndDoesNotEchoSecrets(string upstream, string subnet)
    {
        var environment = LocalProviderEnvironment();
        environment["WHARF_LOCAL_PROVIDER_URL"] = "http://10.249.249.1:19091/v1";
        environment["WHARF_LOCAL_PROVIDER_RELAY_UPSTREAM"] = upstream;
        environment["WHARF_LOCAL_PROVIDER_RELAY_SUBNET"] = subnet;
        string output = $"invalid-relay-{Guid.NewGuid():N}";
        string error = Assert.Throws<RunConfigurationException>(() => DryRunService.Execute(
            new(CliVersion: "1.0.119", OutputDirectory: output), "json", environment, new UserConfiguration())).Message;
        Assert.DoesNotContain("synthetic-secret", error);
        Assert.False(Directory.Exists(output));
    }

    [Theory]
    [InlineData("10.249.249.0/29", "10.249.249.7", false)]
    [InlineData("10.249.248.0/23", "10.249.249.255", false)]
    [InlineData("10.249.248.0/23", "10.249.248.255", true)]
    public void RelayGatewayMustBeAUsableHostAddress(string subnet, string gateway, bool valid)
    {
        var provider = new CopilotLocalProvider(
            "local", $"http://{gateway}:19091/v1", "qwen", 24000, 4096,
            RelayUpstream: "http://127.0.0.1:8080/v1", RelaySubnet: subnet);
        if (valid)
            provider.Validate("copilot", "1.0.119");
        else
            Assert.Throws<CopilotAdapterException>(() => provider.Validate("copilot", "1.0.119"));
    }

    [Theory]
    [InlineData("text")]
    [InlineData("json")]
    public void LocalProviderRenderingRetainsPolicyButNeverCredentials(string format)
    {
        var environment = LocalProviderEnvironment();
        environment["WHARF_TOKEN"] = "synthetic-relay-secret";
        string rendered = DryRunService.Execute(new(CliVersion: "1.0.119"), format,
            environment, new UserConfiguration());
        Assert.Contains("qwen-local", rendered);
        Assert.Contains("http://127.0.0.1:8080/v1", rendered);
        Assert.Contains("24000", rendered);
        Assert.Contains("4096", rendered);
        Assert.DoesNotContain("synthetic-relay-secret", rendered);
        if (format == "json")
        {
            Assert.Contains("[REDACTED]", rendered);
            using JsonDocument document = JsonDocument.Parse(rendered);
            JsonElement provider = document.RootElement.GetProperty("localProvider");
            Assert.True(provider.GetProperty("offline").GetBoolean());
            Assert.Equal(24000, provider.GetProperty("maxPromptTokens").GetInt32());
        }
    }

    internal static Dictionary<string, string?> LocalProviderEnvironment() => new()
    {
        ["WHARF_LOCAL_PROVIDER_NAME"] = "qwen-local",
        ["WHARF_LOCAL_PROVIDER_URL"] = "http://127.0.0.1:8080/v1",
        ["WHARF_LOCAL_PROVIDER_MODEL"] = "qwen",
        ["WHARF_LOCAL_PROVIDER_MAX_PROMPT_TOKENS"] = "24000",
        ["WHARF_LOCAL_PROVIDER_MAX_OUTPUT_TOKENS"] = "4096"
    };

    [Fact]
    public async Task ConcurrentInitializationPreservesDefaultsAndExistingFiles()
    {
        string home = Path.Combine(Path.GetTempPath(), $"wharf-init-{Guid.NewGuid():N}");
        string directory = Path.Combine(home, ".wharf");
        Directory.CreateDirectory(directory);
        string credential = Path.Combine(directory, "copilot");
        File.WriteAllText(credential, "synthetic-credential");
        try
        {
            await Task.WhenAll(Enumerable.Range(0, 12).Select(_ =>
                Task.Run(() => UserConfigurationLoader.EnsureExists(home))));
            string path = Path.Combine(directory, "config.json");
            Assert.NotNull(UserConfigurationLoader.Load(home).K);
            Assert.Empty(Directory.GetFiles(directory, "*.tmp"));
            File.WriteAllText(path, """{"k":7}""");
            UserConfigurationLoader.EnsureExists(home);
            Assert.Equal("""{"k":7}""", File.ReadAllText(path));
            Assert.Equal("synthetic-credential", File.ReadAllText(credential));
        }
        finally
        {
            Directory.Delete(home, recursive: true);
        }
    }

    [Fact]
    public void InitializationFailureIsExplicitAndPreservesObstructingFile()
    {
        string home = Path.Combine(Path.GetTempPath(), $"wharf-init-{Guid.NewGuid():N}");
        Directory.CreateDirectory(home);
        string path = Path.Combine(home, ".wharf");
        File.WriteAllText(path, "not-a-directory");
        try
        {
            RunConfigurationException exception = Assert.Throws<RunConfigurationException>(
                () => UserConfigurationLoader.EnsureExists(home));
            Assert.Contains("cannot initialize user configuration", exception.Message);
            Assert.Equal("not-a-directory", File.ReadAllText(path));
        }
        finally
        {
            Directory.Delete(home, recursive: true);
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void BaselineModesAreRetainedAndRendered(bool noOp, bool oracle)
    {
        RunConfiguration configuration = RunConfigurationResolver.Resolve(
            null, new RunConfigurationOverrides(NoOp: noOp, Oracle: oracle), new Dictionary<string, string?>());
        Assert.Equal(noOp, configuration.NoOp);
        Assert.Equal(oracle, configuration.Oracle);
        using JsonDocument document = JsonDocument.Parse(RunConfigurationRenderer.Render(configuration, "json"));
        Assert.Equal(noOp, document.RootElement.GetProperty("noOp").GetBoolean());
        Assert.Equal(oracle, document.RootElement.GetProperty("oracle").GetBoolean());
        RunConfiguration overridden = RunConfigurationResolver.Resolve(
            null, new RunConfigurationOverrides(NoOp: !noOp, Oracle: !oracle),
            new Dictionary<string, string?>());
        Assert.Equal(!noOp, overridden.NoOp);
        Assert.Equal(!oracle, overridden.Oracle);
    }

    [Fact]
    public void PrecedenceIsFlagThenEnvironmentThenUserConfigThenDefault()
    {
        var defaults = new UserConfiguration(
            K: 3,
            N: 2,
            P: 1);
        var environment = new Dictionary<string, string?>
        {
            ["WHARF_K"] = "5",
            ["WHARF_N"] = "4",
            ["WHARF_MODEL"] = "environment-model"
        };

        RunConfiguration result = RunConfigurationResolver.Resolve(
            defaults,
            new RunConfigurationOverrides(K: 7, CliVersion: "flag-version"),
            environment);

        Assert.Equal(7, result.K);
        Assert.Equal(4, result.N);
        Assert.Equal(1, result.P);
        Assert.Equal("environment-model", result.Model);
        Assert.Equal("default", result.Effort);
        Assert.Equal("flag-version", result.CliVersion);
    }

    [Theory]
    [InlineData("copilot", "1.0.108")]
    [InlineData("claude", "2.1.241")]
    [InlineData("codex", "0.169.0")]
    public void CliVersionUsesFlagThenProviderLatest(
        string cli, string flag)
    {
        var environment = new Dictionary<string, string?>();
        Assert.Equal(flag, RunConfigurationResolver.Resolve(null,
            new RunConfigurationOverrides(Cli: cli, CliVersion: flag), environment).CliVersion);
        Assert.Equal("latest", RunConfigurationResolver.Resolve(null,
            new RunConfigurationOverrides(Cli: cli), environment).CliVersion);
    }

    [Theory]
    [InlineData("copilot", "WHARF_CLI_VERSION")]
    [InlineData("claude", "WHARF_CLI_VERSION")]
    [InlineData("codex", "WHARF_CLI_VERSION")]
    [InlineData("copilot", "CLI_VERSION")]
    [InlineData("claude", "CLI_VERSION")]
    [InlineData("codex", "CLI_VERSION")]
    public void ObsoleteVersionEnvironmentFailsEvenWithExplicitPin(string cli, string variable)
    {
        RunConfigurationException exception = Assert.Throws<RunConfigurationException>(() =>
            RunConfigurationResolver.Resolve(
                null,
                new RunConfigurationOverrides(Cli: cli, CliVersion: "1.2.3"),
                new Dictionary<string, string?> { [variable] = "1.0.108" }));

        Assert.Contains(variable, exception.Message);
        Assert.Contains("unset", exception.Message);
        Assert.Contains("--cli-version", exception.Message);
    }

    [Fact]
    public void EffortUsesFlagBeforeEnvironment()
    {
        RunConfiguration result = RunConfigurationResolver.Resolve(
            null,
            new RunConfigurationOverrides(Model: "custom-model", Effort: "high"),
            new Dictionary<string, string?>
            {
                ["WHARF_EFFORT"] = "medium"
            });

        Assert.Equal("high", result.Effort);
    }

    [Fact]
    public void EffortUsesEnvironmentBeforeDefault()
    {
        RunConfiguration result = RunConfigurationResolver.Resolve(
            null,
            new RunConfigurationOverrides(Model: "custom-model"),
            new Dictionary<string, string?>
            {
                ["WHARF_EFFORT"] = "medium"
            });

        Assert.Equal("medium", result.Effort);
    }

    [Fact]
    public void UsesHydraFusionWithModelDefaultEffortWhenNotConfigured()
    {
        RunConfiguration result = RunConfigurationResolver.Resolve(
            null,
            new RunConfigurationOverrides(),
            new Dictionary<string, string?>());

        Assert.Equal(1, result.K);
        Assert.Equal("hydrafusion", result.Model);
        Assert.Equal("default", result.Effort);
        Assert.Equal("latest", result.CliVersion);
        Assert.Equal(1, result.Retries.MaxAttempts);
        Assert.False(result.RetainWorkspaces);
        Assert.False(result.ShortestFirst);
    }

    [Theory]
    [InlineData("")]
    [InlineData("8")]
    [InlineData("invalid")]
    public void RejectsRemovedContainerCpuEnvironmentEvenForSingleTrial(string value)
    {
        RunConfigurationException exception = Assert.Throws<RunConfigurationException>(() =>
            RunConfigurationResolver.Resolve(
            null, new RunConfigurationOverrides(K: 1, N: 1),
            new Dictionary<string, string?> { ["WHARF_CONTAINER_CPUS"] = value }));
        Assert.Contains("no longer supported", exception.Message);
        Assert.Contains("unset WHARF_CONTAINER_CPUS", exception.Message);
    }

    [Fact]
    public void DryRunNoLongerRendersContainerCpuSetting()
    {
        string json = DryRunService.Execute(new RunConfigurationOverrides(),
            "json", new Dictionary<string, string?>(), new UserConfiguration());
        string text = DryRunService.Execute(new RunConfigurationOverrides(),
            "text", new Dictionary<string, string?>(), new UserConfiguration());
        using JsonDocument document = JsonDocument.Parse(json);

        Assert.False(document.RootElement.TryGetProperty("containerCpus", out _));
        Assert.DoesNotContain("containerCpus", text);
    }

    [Fact]
    public void UserConfigLoadsOperationalDefaultsIntoDryRunWithoutOutput()
    {
        string home = Path.Combine(Path.GetTempPath(), $"wharf-config-{Guid.NewGuid():N}");
        string directory = Path.Combine(home, ".wharf");
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "config.json"), """
            {"schemaVersion":"1.0","k":2,"n":8,"p":6,
             "timeouts":{"setupSeconds":90,"agentSeconds":180,"verifierSeconds":60},
             "retries":{"maxAttempts":2,"backoffSeconds":3},"outputFormat":"json",
             "retainWorkspaces":true,"shortestFirst":true}
            """);
        try
        {
            UserConfiguration defaults = UserConfigurationLoader.Load(home);
            string output = $"wharf-preview-{Guid.NewGuid():N}";
            string rendered = DryRunService.Execute(new RunConfigurationOverrides(OutputDirectory: output),
                null, new Dictionary<string, string?>(), defaults);
            using JsonDocument document = JsonDocument.Parse(rendered);
            Assert.Equal(2, document.RootElement.GetProperty("k").GetInt32());
            Assert.Equal(8, document.RootElement.GetProperty("n").GetInt32());
            Assert.Equal(6, document.RootElement.GetProperty("p").GetInt32());
            Assert.Equal(180, document.RootElement.GetProperty("timeouts").GetProperty("agentSeconds").GetInt32());
            Assert.Equal(2, document.RootElement.GetProperty("retries").GetProperty("maxAttempts").GetInt32());
            Assert.True(document.RootElement.GetProperty("retainWorkspaces").GetBoolean());
            Assert.True(document.RootElement.GetProperty("shortestFirst").GetBoolean());
            Assert.False(Directory.Exists(output));
        }
        finally
        {
            Directory.Delete(home, recursive: true);
        }
    }

    [Fact]
    public void ShortestFirstIsOptIn()
    {
        RunConfiguration result = RunConfigurationResolver.Resolve(
            null,
            new RunConfigurationOverrides(ShortestFirst: true),
            new Dictionary<string, string?>());

        Assert.True(result.ShortestFirst);
    }

    [Fact]
    public void ReadsHydraFusionFromShortModelEnvironmentVariable()
    {
        RunConfiguration result = RunConfigurationResolver.Resolve(
            null,
            new RunConfigurationOverrides(),
            new Dictionary<string, string?> { ["MODEL"] = "hydrafusion" });

        Assert.Equal("hydrafusion", result.Model);
        Assert.Equal("default", result.Effort);
    }

    [Fact]
    public void RejectsInvalidHydraFusionEffort()
    {
        RunConfiguration result = RunConfigurationResolver.Resolve(
            null,
            new RunConfigurationOverrides(Model: "hydrafusion", Effort: "invalid"),
            new Dictionary<string, string?>());

        RunConfigurationException exception = Assert.Throws<RunConfigurationException>(
            () => RunConfigurationValidator.Validate(result));

        Assert.Contains("effort", exception.Message);
    }

    [Fact]
    public void AcceptsDefaultEffortFromEnvironment()
    {
        RunConfiguration result = RunConfigurationResolver.Resolve(
            null,
            new RunConfigurationOverrides(),
            new Dictionary<string, string?> { ["WHARF_EFFORT"] = "default" });

        RunConfigurationValidator.Validate(result);

        Assert.Equal("default", result.Effort);
    }

    [Fact]
    public void DefaultsConcurrencyToFour()
    {
        RunConfiguration result = RunConfigurationResolver.Resolve(
            null,
            new RunConfigurationOverrides(),
            new Dictionary<string, string?>());

        Assert.Equal(4, result.N);
        Assert.Equal(4, result.P);
    }

    [Fact]
    public void AllowsWholeTrialRetriesToBeDisabled()
    {
        RunConfiguration configuration = RunConfigurationResolver.Resolve(
            new UserConfiguration(Retries: new RetryPolicy(MaxAttempts: 0)),
            new RunConfigurationOverrides(),
            new Dictionary<string, string?>());

        RunConfigurationValidator.Validate(configuration);

        Assert.Equal(0, configuration.Retries.MaxAttempts);
    }

    [Fact]
    public void RejectsUnsupportedReportTimeout()
    {
        RunConfiguration configuration = RunConfigurationResolver.Resolve(
            new UserConfiguration(Timeouts: new PhaseTimeouts(ReportSeconds: 30)),
            new RunConfigurationOverrides(),
            new Dictionary<string, string?>());

        RunConfigurationException exception = Assert.Throws<RunConfigurationException>(
            () => RunConfigurationValidator.Validate(configuration));

        Assert.Contains("reportSeconds", exception.Message);
        Assert.Contains("not supported", exception.Message);
    }

    [Fact]
    public void RetainWorkspacesUsesFlagEnvironmentUserConfigDefaultPrecedence()
    {
        var defaults = new UserConfiguration(RetainWorkspaces: true);

        RunConfiguration environmentResult = RunConfigurationResolver.Resolve(
            defaults,
            new RunConfigurationOverrides(),
            new Dictionary<string, string?> { ["WHARF_RETAIN_WORKSPACES"] = "0" });
        RunConfiguration flagResult = RunConfigurationResolver.Resolve(
            defaults,
            new RunConfigurationOverrides(RetainWorkspaces: true),
            new Dictionary<string, string?> { ["WHARF_RETAIN_WORKSPACES"] = "false" });

        Assert.False(environmentResult.RetainWorkspaces);
        Assert.True(flagResult.RetainWorkspaces);
    }

    [Fact]
    public void RejectsInvalidRetainWorkspacesEnvironmentValue()
    {
        RunConfigurationException exception = Assert.Throws<RunConfigurationException>(
            () => RunConfigurationResolver.Resolve(
                null,
                new RunConfigurationOverrides(),
                new Dictionary<string, string?>
                {
                    ["WHARF_RETAIN_WORKSPACES"] = "sometimes"
                }));

        Assert.Contains("retainWorkspaces", exception.Message);
    }

    [Fact]
    public void CapsPreparationConcurrencyAtTaskConcurrency()
    {
        RunConfiguration result = RunConfigurationResolver.Resolve(
            null,
            new RunConfigurationOverrides(N: 2, P: 8),
            new Dictionary<string, string?>());

        Assert.Equal(2, result.N);
        Assert.Equal(2, result.P);
    }

    [Fact]
    public void SupportsShortConcurrencyEnvironmentNames()
    {
        RunConfiguration result = RunConfigurationResolver.Resolve(
            null,
            new RunConfigurationOverrides(),
            new Dictionary<string, string?>
            {
                ["N"] = "1",
                ["P"] = "4"
            });

        Assert.Equal(1, result.N);
        Assert.Equal(1, result.P);
    }

    [Fact]
    public void ShortConcurrencyNamesOverrideWharfPrefixedValues()
    {
        RunConfiguration result = RunConfigurationResolver.Resolve(
            null,
            new RunConfigurationOverrides(),
            new Dictionary<string, string?>
            {
                ["N"] = "1",
                ["P"] = "1",
                ["WHARF_N"] = "4",
                ["WHARF_P"] = "4"
            });

        Assert.Equal(1, result.N);
        Assert.Equal(1, result.P);
    }

    [Fact]
    public void RendererIsDeterministicAndRedactsSecrets()
    {
        RunConfiguration configuration = RunConfigurationResolver.Resolve(
            new UserConfiguration(K: 2, OutputFormat: "json"),
            new RunConfigurationOverrides(OutputDirectory: "preview"),
            new Dictionary<string, string?> { ["WHARF_TOKEN"] = "top-secret" });

        RunConfigurationValidator.Validate(configuration);
        string first = RunConfigurationRenderer.Render(configuration, "json");
        string second = RunConfigurationRenderer.Render(configuration, "json");

        Assert.Equal(first, second);
        Assert.DoesNotContain("top-secret", first);
        Assert.Contains("[REDACTED]", first);
        Assert.NotNull(JsonDocument.Parse(first));
    }

    [Fact]
    public void SecretEnvironmentValuesAreRedacted()
    {
        RunConfiguration configuration = RunConfigurationResolver.Resolve(
            null,
            new RunConfigurationOverrides(),
            new Dictionary<string, string?> { ["WHARF_TOKEN"] = "environment-secret" });

        string output = RunConfigurationRenderer.Render(configuration, "json");

        Assert.DoesNotContain("environment-secret", output);
        Assert.Contains("[REDACTED]", output);
    }

    [Theory]
    [InlineData("""{"unknown":true}""")]
    [InlineData("""{"b":2}""")]
    [InlineData("""{"containerCpus":8}""")]
    [InlineData("""{"cliVersion":"1.2.3"}""")]
    [InlineData("""{"credentials":{"token":"synthetic"}}""")]
    [InlineData("""{"model":"custom"}""")]
    [InlineData("""{"outputDirectory":"elsewhere"}""")]
    [InlineData("""{"schemaVersion":"2.0"}""")]
    [InlineData("""{"k":0}""")]
    [InlineData("""{"p":0}""")]
    [InlineData("""{"retries":{"maxAttempts":-1}}""")]
    [InlineData("""{"timeouts":{"reportSeconds":30}}""")]
    [InlineData("""{"timeouts":{"agentSeconds":0}}""")]
    [InlineData("""{"k":1,"k":2}""")]
    [InlineData("""{"timeouts":{"agentSeconds":1,"agentSeconds":2}}""")]
    [InlineData("""{"timeouts":{"unknown":1}}""")]
    [InlineData("""{"K":2}""")]
    [InlineData("""{"k":"2"}""")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("{")]
    public void InvalidUserConfigIsRejected(string json)
    {
        string home = Path.Combine(Path.GetTempPath(), $"wharf-config-{Guid.NewGuid():N}");
        Directory.CreateDirectory(Path.Combine(home, ".wharf"));
        File.WriteAllText(Path.Combine(home, ".wharf", "config.json"), json);
        try
        {
            Assert.Throws<RunConfigurationException>(() => UserConfigurationLoader.Load(home));
        }
        finally
        {
            Directory.Delete(home, recursive: true);
        }
    }

    [Fact]
    public void MissingUserConfigDoesNotCreateDirectories()
    {
        string home = Path.Combine(Path.GetTempPath(), $"wharf-missing-{Guid.NewGuid():N}");
        Assert.Equal(new UserConfiguration(), UserConfigurationLoader.Load(home));
        Assert.False(Directory.Exists(home));
    }

    [Fact]
    public void InvalidOutputDirectoryIsRejected()
    {
        RunConfiguration configuration = RunConfigurationResolver.Resolve(
            null,
            new RunConfigurationOverrides(OutputDirectory: "/absolute"),
            new Dictionary<string, string?>());

        RunConfigurationException exception = Assert.Throws<RunConfigurationException>(
            () => RunConfigurationValidator.Validate(configuration));

        Assert.Contains("relative", exception.Message);
    }

    [Fact]
    public void InaccessibleUserConfigDoesNotSilentlyUseDefaults()
    {
        string home = Path.Combine(Path.GetTempPath(), $"wharf-config-{Guid.NewGuid():N}");
        Directory.CreateDirectory(Path.Combine(home, ".wharf", "config.json"));
        try
        {
            RunConfigurationException exception = Assert.Throws<RunConfigurationException>(
                () => UserConfigurationLoader.Load(home));
            Assert.Contains("cannot read user configuration", exception.Message);
        }
        finally
        {
            Directory.Delete(home, recursive: true);
        }
    }
}
