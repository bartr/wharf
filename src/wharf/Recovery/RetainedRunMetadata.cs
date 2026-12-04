using System.Text.Json;
using Wharf.Configuration;
using Wharf.State;
using Wharf.Tasks;
using Wharf.Run;
using Wharf.Copilot;

namespace Wharf.Recovery;

internal sealed record RetainedTaskIdentity(
    string TaskId,
    string SourceChecksum);

internal sealed record RetainedRunMetadata(
    string SchemaVersion,
    string TaskRoot,
    RunConfiguration Configuration,
    IReadOnlyList<RetainedTaskIdentity> Tasks,
    IReadOnlyDictionary<string, string>? OracleSolutions = null,
    string? Backend = null,
    string? KubeContext = null);

internal static class RetainedRunMetadataStore
{
    public const string FileName = "run-plan.json";
    private const string SchemaVersion = "1.0";

    public static void Write(
        string runDirectory,
        string taskRoot,
        RunConfiguration configuration,
        IReadOnlyList<HarborTask> tasks,
        string? backend = null,
        string? kubeContext = null)
    {
        configuration.LocalProvider?.Validate(configuration.Cli, configuration.CliVersion);
        var metadata = new RetainedRunMetadata(
            SchemaVersion,
            Path.GetFullPath(taskRoot),
            configuration with { Credentials = new SecretSettings() },
            tasks.Select(task => new RetainedTaskIdentity(
                    task.TaskId,
                    task.SourceChecksum))
                .ToArray(),
            configuration.Oracle
                ? tasks.ToDictionary(task => task.TaskId,
                    task => BaselineRunService.SolutionChecksum(Path.Combine(task.RootPath, "solution")),
                    StringComparer.Ordinal)
                : null,
            backend,
            kubeContext);
        AtomicFile.Replace(
            Path.Combine(runDirectory, FileName),
            JsonSerializer.Serialize(metadata, StateJson.Options));
    }

    public static RetainedRunMetadata? Read(string runDirectory)
    {
        string path = Path.Combine(runDirectory, FileName);
        if (!File.Exists(path))
            return null;

        try
        {
            RetainedRunMetadata metadata = JsonSerializer.Deserialize<RetainedRunMetadata>(
                File.ReadAllText(path),
                StateJson.Options) ?? throw new RecoveryException("resume run plan is null");
            if (!string.Equals(metadata.SchemaVersion, SchemaVersion, StringComparison.Ordinal))
            {
                throw new RecoveryException(
                    $"unsupported resume run plan schema: {metadata.SchemaVersion}");
            }

            if (string.IsNullOrWhiteSpace(metadata.TaskRoot) ||
                metadata.Configuration is null || metadata.Tasks is null || metadata.Tasks.Count == 0 ||
                string.IsNullOrWhiteSpace(metadata.Configuration.Model) ||
                string.IsNullOrWhiteSpace(metadata.Configuration.Effort) ||
                string.IsNullOrWhiteSpace(metadata.Configuration.CliVersion) ||
                string.IsNullOrWhiteSpace(metadata.Configuration.Cli) ||
                metadata.Tasks.Any(task => task is null ||
                    string.IsNullOrWhiteSpace(task.TaskId) || string.IsNullOrWhiteSpace(task.SourceChecksum)))
                throw new RecoveryException("resume run plan is incomplete");
            if (metadata.Tasks.Select(task => task.TaskId).Distinct(StringComparer.Ordinal).Count() !=
                metadata.Tasks.Count)
            {
                throw new RecoveryException("resume run plan contains duplicate task IDs");
            }
            if (metadata.Backend is not (null or "docker" or "kubernetes") ||
                (metadata.Backend == "kubernetes" ? string.IsNullOrWhiteSpace(metadata.KubeContext) :
                    metadata.KubeContext is not null) ||
                metadata.KubeContext?.Any(char.IsControl) == true ||
                metadata.Backend == "kubernetes" && (metadata.Configuration.K != 1 ||
                    metadata.Configuration.N != 1 || metadata.Configuration.P != 1 || metadata.Tasks.Count != 1))
                throw new RecoveryException("run plan has invalid backend/context provenance");

            metadata.Configuration.LocalProvider?.Validate(
                metadata.Configuration.Cli, metadata.Configuration.CliVersion);
            return metadata;
        }
        catch (CopilotAdapterException exception)
        {
            throw new RecoveryException($"resume run plan has invalid local provider policy: {exception.Message}");
        }
        catch (JsonException exception)
        {
            throw new RecoveryException(
                $"resume run plan contains malformed JSON: {path}: {exception.Message}");
        }
    }
}
