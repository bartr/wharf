using System.Text.Json;
using Tomlyn;
using Tomlyn.Model;
using Wharf.Configuration;
using Wharf.Host;
using Wharf.Logging;
using Wharf.Run;
using Wharf.Tasks;
using Wharf.Kubernetes;
using Wharf.Agent;
using Wharf.Copilot;
using Wharf.Recovery;
using Wharf.State;
using Wharf.Verifier;

namespace Wharf.Smoke;

public sealed record SmokeResult(
    HostCheckReport Host,
    string Status,
    string TaskId,
    string TaskRoot,
    string TaskManifestPath,
    string OutputDirectory,
    int ExitCode);

public sealed class SmokeService
{
    private readonly HarborTaskLoader taskLoader;
    private readonly RunService runService;
    internal Func<RunConfiguration, CopilotInvocation>? KubernetesInvocationFactory { get; init; }
    internal string KubectlExecutable { get; init; } = "kubectl";
    internal Func<string, KubernetesSmokeBackend>? KubernetesBackendFactory { get; init; }

    public SmokeService(
        HarborTaskLoader? taskLoader = null,
        RunService? runService = null)
    {
        this.taskLoader = taskLoader ?? new HarborTaskLoader();
        this.runService = runService ?? new RunService(taskLoader);
    }

    public SmokeResult Run(
        string taskRoot,
        string outputDirectory,
        HostCheckReport host,
        WharfLogger logger,
        string? include = null,
        string? cli = null,
        string? model = null,
        string? effort = null,
        string? cliVersion = null,
        UserConfiguration? defaults = null,
        string? kubeContext = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(taskRoot) || !Directory.Exists(taskRoot))
            throw new SmokeException($"smoke task directory does not exist: {taskRoot}");
        if (string.IsNullOrWhiteSpace(outputDirectory))
            throw new SmokeException("smoke output directory is required");

        string resolvedTaskRoot = Path.GetFullPath(taskRoot);
        string resolvedOutput = Path.GetFullPath(outputDirectory);
        logger.Info($"smoke validating task directory {resolvedTaskRoot}");
        IReadOnlyList<HarborTask> tasks = taskLoader.Load(resolvedTaskRoot);
        if (tasks.Count == 0)
            throw new SmokeException($"smoke task directory contains no task.toml files: {resolvedTaskRoot}");

        HarborTask task = SelectTask(resolvedTaskRoot, tasks, include);
        logger.Info($"smoke selected task {task.TaskId}");
        if (kubeContext is null && !host.IsSuccess)
        {
            return new SmokeResult(
                host,
                "qualification-blocked",
                task.TaskId,
                resolvedTaskRoot,
                Path.Combine(task.RootPath, "task.toml"),
                resolvedOutput,
                host.ExitCode);
        }

        RunConfiguration configuration = ResolveConfiguration(
            resolvedOutput, cli, model, effort, cliVersion, defaults: defaults);
        KubernetesSmokeBackend? backend = kubeContext is null ? null :
            KubernetesBackendFactory?.Invoke(kubeContext) ?? new KubernetesSmokeBackend(kubeContext, KubectlExecutable);
        try
        {
            RunService selectedRun = backend is null ? runService : new RunService(taskLoader,
                backend, backend, new AgentExecutionService(backend),
                invocationFactory: KubernetesInvocationFactory, verifierPreparation: backend);
            RunResult result = selectedRun.Execute(
                resolvedTaskRoot,
                resolvedOutput,
                configuration,
                logger,
                [task],
                "smoke",
                cancellationToken);

            bool accepted = backend is null || KubernetesPassed(result, backend.FinalProof);
            string status = backend is null ? result.Status : accepted ? "passed" : "qualification-failed";
            WriteSmokeSelection(result, task, resolvedTaskRoot, status);
            return new SmokeResult(
                host,
                status,
                task.TaskId,
                resolvedTaskRoot,
                Path.Combine(task.RootPath, "task.toml"),
                resolvedOutput,
                accepted ? 0 : 1);
        }
        finally
        {
            backend?.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }
    }

    internal static bool KubernetesPassed(RunResult result, bool finalProof)
    {
        if (!finalProof || result.Status != "completed")
            return false;
        string run = Path.Combine(result.JobDirectory, result.AttemptDirectory);
        string[] trials = Directory.EnumerateDirectories(run)
            .Where(directory => File.Exists(Path.Combine(directory, "result.json"))).ToArray();
        if (trials.Length != 1)
            return false;
        string trial = trials[0];
        if (!new[] { "agent/result.json", "agent/stdout.log", "agent/stderr.log", "agent/trajectory.jsonl",
            "agent/patch.diff", "verifier/trial-result.json", "verifier/stdout.log", "verifier/stderr.log",
            "verifier/reward.json", "artifacts/model.patch" }.All(name => File.Exists(Path.Combine(trial, name))))
            return false;
        using JsonDocument terminal = JsonDocument.Parse(File.ReadAllText(Path.Combine(trial, "result.json")));
        using JsonDocument reward = JsonDocument.Parse(File.ReadAllText(Path.Combine(trial, "verifier", "reward.json")));
        RetainedRunMetadata? metadata = RetainedRunMetadataStore.Read(run);
        AgentEvidenceSummary? agent = JsonSerializer.Deserialize<AgentEvidenceSummary>(
            File.ReadAllText(Path.Combine(trial, "agent", "result.json")), StateJson.Options);
        TrialResult? verified = JsonSerializer.Deserialize<TrialResult>(
            File.ReadAllText(Path.Combine(trial, "verifier", "trial-result.json")), StateJson.Options);
        if (metadata?.Backend != "kubernetes" || metadata.Tasks.Count != 1 || agent is null || verified is null ||
            agent.TaskId != metadata.Tasks[0].TaskId || verified.TaskId != agent.TaskId ||
            terminal.RootElement.GetProperty("taskId").GetString() != agent.TaskId ||
            terminal.RootElement.GetProperty("attempt").GetInt32() != 1 ||
            agent.Status == "unfinished" || agent.ErrorType is "AgentTimeout" or "AgentUnfinished" or AgentQuotaFailure.ErrorType ||
            verified.Status != "passed" || verified.Metrics?.PassAt != 1)
            return false;
        return terminal.RootElement.GetProperty("status").GetString() == "passed" &&
            reward.RootElement.GetProperty("reward").GetInt32() == 1;
    }

    internal static RunConfiguration ResolveConfiguration(
        string outputDirectory,
        string? cli = null,
        string? model = null,
        string? effort = null,
        string? cliVersion = null,
        IReadOnlyDictionary<string, string?>? environment = null,
        UserConfiguration? defaults = null)
    {
        if (environment is null)
        {
            var values = new Dictionary<string, string?>
            {
                ["MODEL"] = Environment.GetEnvironmentVariable("MODEL"),
                ["WHARF_MODEL"] = Environment.GetEnvironmentVariable("WHARF_MODEL"),
                ["WHARF_EFFORT"] = Environment.GetEnvironmentVariable("WHARF_EFFORT"),
                ["WHARF_CLI_VERSION"] = Environment.GetEnvironmentVariable("WHARF_CLI_VERSION"),
                ["CLI_VERSION"] = Environment.GetEnvironmentVariable("CLI_VERSION"),
                ["WHARF_CLI"] = Environment.GetEnvironmentVariable("WHARF_CLI"),
                ["WHARF_CONTAINER_CPUS"] = Environment.GetEnvironmentVariable("WHARF_CONTAINER_CPUS"),
                ["WHARF_API_KEY"] = Environment.GetEnvironmentVariable("WHARF_API_KEY"),
                ["WHARF_TOKEN"] = Environment.GetEnvironmentVariable("WHARF_TOKEN"),
                ["WHARF_PASSWORD"] = Environment.GetEnvironmentVariable("WHARF_PASSWORD")
            };
            foreach (string name in RunConfigurationResolver.LocalProviderEnvironmentNames)
                values[name] = Environment.GetEnvironmentVariable(name);
            environment = values;
        }
        RunConfiguration configuration = RunConfigurationResolver.Resolve(
            defaults ?? UserConfigurationLoader.Load(),
            new RunConfigurationOverrides(
                K: 1,
                N: 1,
                P: 1,
                Cli: cli,
                Model: model,
                Effort: effort,
                CliVersion: cliVersion,
                OutputDirectory: outputDirectory),
            environment);
        RunConfigurationValidator.Validate(configuration with { OutputDirectory = "jobs" });
        return configuration;
    }

    private static void WriteSmokeSelection(
        RunResult result,
        HarborTask task,
        string taskRoot,
        string? status = null)
    {
        string attemptDirectory = Path.Combine(
            result.JobDirectory,
            result.AttemptDirectory);
        string? trialDirectory = Directory
            .EnumerateDirectories(
                attemptDirectory,
                $"{SanitizePathPart(task.TaskId)}__*",
                SearchOption.TopDirectoryOnly)
            .OrderByDescending(path => path, StringComparer.Ordinal)
            .FirstOrDefault();
        if (trialDirectory is null)
            return;

        var selection = new
        {
            taskRoot,
            taskId = task.TaskId,
            taskManifest = Path.Combine(task.RootPath, "task.toml"),
            status = status ?? result.Status
        };
        JsonSerializerOptions options = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            WriteIndented = true
        };
        File.WriteAllText(
            Path.Combine(trialDirectory, "smoke-selection.json"),
            JsonSerializer.Serialize(selection, options));
    }

    private static HarborTask SelectTask(
        string taskRoot,
        IReadOnlyList<HarborTask> tasks,
        string? include)
    {
        string datasetPath = Path.Combine(taskRoot, "dataset.toml");
        if (File.Exists(datasetPath))
        {
            TomlTable dataset;
            try
            {
                dataset = Toml.ToModel(File.ReadAllText(datasetPath));
            }
            catch (TomlException exception)
            {
                throw new SmokeException($"invalid smoke dataset manifest: {datasetPath}: {exception.Message}");
            }

            if (dataset.TryGetValue("tasks", out object? value) &&
                value is TomlTableArray entries)
            {
                TomlTable? selected = entries
                    .Where(entry => entry.TryGetValue("name", out object? name) && name is string)
                    .FirstOrDefault(entry => include is null ||
                        MatchesInclude((string)entry["name"], include));
                if (selected is not null &&
                    selected.TryGetValue("name", out object? nameValue) &&
                    nameValue is string name)
                {
                    string taskId = name.Split('/').Last();
                    HarborTask? task = tasks.FirstOrDefault(item =>
                        string.Equals(item.TaskId, taskId, StringComparison.Ordinal) ||
                        string.Equals(Path.GetFileName(item.RootPath), taskId, StringComparison.Ordinal));
                    if (task is not null)
                        return task;
                }
            }
        }

        if (!string.IsNullOrWhiteSpace(include))
        {
            HarborTask? included = tasks.FirstOrDefault(item =>
                MatchesInclude(item.TaskId, include) ||
                MatchesInclude(Path.GetFileName(item.RootPath), include));
            if (included is not null)
                return included;
            throw new SmokeException($"smoke task include did not match a task: {include}");
        }

        return tasks.OrderBy(item => item.TaskId, StringComparer.Ordinal).First();
    }

    private static bool MatchesInclude(string value, string include) =>
        string.Equals(value, include, StringComparison.OrdinalIgnoreCase) ||
        value.EndsWith('/' + include, StringComparison.OrdinalIgnoreCase);

    private static string SanitizePathPart(string value)
    {
        var invalidCharacters = new HashSet<char>(Path.GetInvalidFileNameChars());
        return new string(value.Select(character =>
            invalidCharacters.Contains(character) ? '_' : character).ToArray());
    }
}

public sealed class SmokeException(string message) : Exception(message);
