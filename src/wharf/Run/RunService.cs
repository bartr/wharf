using System.Text.Json;
using System.Text.Json.Nodes;
using System.Diagnostics;
using Tomlyn;
using Tomlyn.Model;
using Wharf.Agent;
using Wharf.Configuration;
using Wharf.Copilot;
using Wharf.Docker;
using Wharf.Execution;
using Wharf.Image;
using Wharf.Logging;
using Wharf.Recovery;
using Wharf.State;
using Wharf.Tasks;
using Wharf.Verifier;

namespace Wharf.Run;

public sealed record RunResult(
    string Status,
    string DatasetRoot,
    string? DatasetManifest,
    int TaskCount,
    string OutputDirectory,
    string JobDirectory,
    string AttemptDirectory);

public sealed record RunResumeTarget(
    string RunDirectory,
    IReadOnlyList<RetainedResumeAttempt> Attempts);

internal sealed record VerifierRetryOutcome(
    TrialResult Result,
    int RetryCount);

public sealed class RunService
{
    private readonly HarborTaskLoader taskLoader;
    private readonly IAgentImagePreparer? imagePreparer;
    private readonly IAgentWorkspacePreparer workspacePreparer;
    private readonly AgentExecutionService agentExecution;
    private readonly PristineVerifierService verifier;
    private readonly Func<RunConfiguration, CopilotInvocation> invocationFactory;
    private readonly IVerifierPreparation? verifierPreparation;

    public RunService(
        HarborTaskLoader? taskLoader = null,
        IAgentImagePreparer? imagePreparer = null,
        IAgentWorkspacePreparer? workspacePreparer = null,
        AgentExecutionService? agentExecution = null,
        PristineVerifierService? verifier = null,
        Func<RunConfiguration, CopilotInvocation>? invocationFactory = null,
        IVerifierPreparation? verifierPreparation = null)
    {
        this.taskLoader = taskLoader ?? new HarborTaskLoader();
        this.imagePreparer = imagePreparer;
        this.workspacePreparer = workspacePreparer ?? new DockerAgentWorkspacePreparer();
        this.agentExecution = agentExecution ?? new AgentExecutionService(new DockerAgentRunner());
        this.verifier = verifier ?? new PristineVerifierService(
            new FilePristineWorkspaceFactory(),
            new GitPatchApplier(),
            new ProcessVerifierRunner());
        this.invocationFactory = invocationFactory ?? PrepareInvocation;
        this.verifierPreparation = verifierPreparation;
    }

    public RunResult Execute(
        string taskRoot,
        string outputDirectory,
        RunConfiguration configuration,
        WharfLogger logger,
        IReadOnlyList<HarborTask>? selectedTasks = null,
        string attemptPrefix = "all",
        CancellationToken cancellationToken = default,
        RunResumeTarget? resume = null,
        int? batchSize = null)
    {
        RunBatch.ValidateSize(batchSize);
        RetainedRunMetadata? retainedPlan = resume is null ? null : RetainedRunMetadataStore.Read(resume.RunDirectory);
        if (retainedPlan?.Configuration.LocalProvider != configuration.LocalProvider && retainedPlan is not null)
            throw new RunException("resume must restore immutable local provider policy; " +
                CopilotLocalProvider.LiveExecutionBlockedMessage);
        if (configuration.LocalProvider is { } localProvider)
        {
            RunConfigurationValidator.Validate(configuration with { OutputDirectory = "jobs" });
            if (localProvider.RelaySubnet is null || localProvider.RelayUpstream is null)
                throw new RunException(CopilotLocalProvider.LiveExecutionBlockedMessage +
                    "; configure relayUpstream and relaySubnet");
            if (verifierPreparation is not null)
                throw new RunException("local provider relay requires the Docker backend");
        }
        if (retainedPlan?.Backend == "kubernetes")
            throw new RunException("Kubernetes smoke continuation is unsupported");
        if (verifierPreparation is not null && (resume is not null || batchSize is not null ||
            configuration.NoOp || configuration.Oracle || configuration.K != 1 ||
            configuration.N != 1 || configuration.P != 1))
            throw new RunException("Kubernetes smoke requires a new AI run with K=N=P=1 and no batch continuation");
        IAgentImagePreparer imagePreparer = this.imagePreparer ??
            new DockerAgentImagePreparer(cli: configuration.Cli);
        string resolvedRoot = Path.GetFullPath(taskRoot);
        if (!Directory.Exists(resolvedRoot))
            throw new RunException($"run task directory does not exist: {resolvedRoot}");

        string datasetPath = Path.Combine(resolvedRoot, "dataset.toml");
        string? datasetManifest = File.Exists(datasetPath) ? datasetPath : null;
        if (datasetManifest is not null)
        {
            try
            {
                TomlTable dataset = Toml.ToModel(File.ReadAllText(datasetManifest));
                if (!dataset.ContainsKey("dataset"))
                    throw new RunException($"dataset manifest is missing [dataset]: {datasetManifest}");
            }
            catch (TomlException exception)
            {
                throw new RunException($"invalid dataset manifest: {datasetManifest}: {exception.Message}");
            }
        }

        IReadOnlyList<HarborTask> tasks = selectedTasks ?? taskLoader.Load(resolvedRoot);
        if (tasks.Count == 0)
            throw new RunException($"run task directory contains no task.toml files: {resolvedRoot}");

        if (configuration.NoOp || configuration.Oracle)
        {
            if (batchSize is not null)
                throw new RunException("batch mode requires an AI agent run, not --no-op or --oracle");
            return new BaselineRunService(imagePreparer).Execute(
                resolvedRoot, outputDirectory, configuration, logger, tasks,
                attemptPrefix, cancellationToken, resume);
        }

        using RunBatch? resumedBatch = resume is null ? null : new RunBatch(resume.RunDirectory);
        if (resume is not null)
        {
            RetainedResumePlan refreshed = new RetainedRunResumePlanner().Plan(
                resume.RunDirectory, taskRoot, configuration.N, configuration.P);
            resume = new RunResumeTarget(refreshed.RunDirectory, refreshed.Attempts);
            if (RetainedRunMetadataStore.Read(resume.RunDirectory) is { } retained)
            {
                var ids = retained.Tasks.Select(task => task.TaskId).ToHashSet(StringComparer.Ordinal);
                tasks = taskLoader.Load(resolvedRoot).Where(task => ids.Contains(task.TaskId)).ToArray();
            }
        }
        IReadOnlyList<TaskAttempt> scheduledAttempts = resume is null
            ? TaskSelector.OrderAttemptsForAdmission(
                TaskSelector.ExpandAttempts(tasks, configuration.K),
                configuration.ShortestFirst)
            : resume.Attempts.Select(item => item.Attempt).ToArray();
        int plannedRuns = resume is null ? tasks.Count * configuration.K :
            (RetainedRunMetadataStore.Read(resume.RunDirectory)?.Tasks.Count ?? tasks.Count) *
            configuration.K;
        int initialPending = scheduledAttempts.Count;
        scheduledAttempts = scheduledAttempts.Take(batchSize ?? scheduledAttempts.Count).ToArray();
        string runId = Guid.NewGuid().ToString("N")[..8];
        CopilotInvocation invocation = invocationFactory(configuration);
        if (invocation.LocalProvider != configuration.LocalProvider)
            throw new RunException(CopilotLocalProvider.LiveExecutionBlockedMessage);
        using LocalProviderNetwork? localNetwork = configuration.LocalProvider is null ? null :
            LocalProviderNetwork.CreateAsync(configuration.LocalProvider,
                invocation.CredentialValue ?? throw new RunException("local relay bearer credential is required"),
                message => logger.Info(message,
                    message.Contains("cleanup failed", StringComparison.Ordinal) ? message : null,
                    message.Contains("cleanup failed", StringComparison.Ordinal) ? "LocalProviderCleanup" : null),
                cancellationToken).GetAwaiter().GetResult();

        async Task<AgentExecutionRequest> PrepareWorkspaceAsync(
            AgentExecutionRequest request, CancellationToken preparationCancellationToken)
        {
            await workspacePreparer.PrepareAsync(request, preparationCancellationToken);
            if (localNetwork is null)
                return request;
            string name = request.ContainerName ?? throw new AgentExecutionException("local agent container identity is required");
            try
            {
                await localNetwork.AuthorizeAsync(name, preparationCancellationToken);
                return request with { LocalProviderNetwork = localNetwork };
            }
            catch
            {
                DockerProcessResult removed = await DockerAgentProcess.RunAsync(
                    ["rm", "--force", name], null, null, CancellationToken.None);
                if (removed.ExitCode != 0)
                    logger.Info("local agent authorization cleanup failed", removed.StandardError, "LocalProviderCleanup");
                throw;
            }
        }
        configuration = configuration with { CliVersion = invocation.EffectiveVersion };
        string resolvedOutput = Path.GetFullPath(outputDirectory);
        string jobDirectory;
        string attemptDirectory;
        if (resume is null)
        {
            jobDirectory = Path.Combine(
                resolvedOutput,
                BuildJobDirectoryName(
                    configuration.Model,
                    configuration.Effort,
                    configuration.CliVersion,
                    invocation.EffectiveVersion,
                    configuration.Cli));
            Directory.CreateDirectory(jobDirectory);
            attemptDirectory = CreateAttemptDirectory(jobDirectory, attemptPrefix);
        }
        else
        {
            string runDirectory = Path.GetFullPath(resume.RunDirectory);
            if (!Directory.Exists(runDirectory))
                throw new RunException($"resume run directory does not exist: {runDirectory}");
            jobDirectory = Directory.GetParent(runDirectory)?.FullName
                ?? throw new RunException($"resume run directory has no parent: {runDirectory}");
            attemptDirectory = Path.GetFileName(runDirectory);
        }
        if (resume is null)
        {
            RetainedRunMetadataStore.Write(
                Path.Combine(jobDirectory, attemptDirectory),
                resolvedRoot,
                configuration,
                tasks,
                verifierPreparation?.Backend,
                verifierPreparation?.Context);
            verifierPreparation?.InitializeRun(
                Path.Combine(jobDirectory, attemptDirectory), configuration, tasks);
        }
        using RunBatch? createdBatch = resume is null
            ? new RunBatch(Path.Combine(jobDirectory, attemptDirectory))
            : null;
        RunBatch batch = resumedBatch ?? createdBatch!;
        batch.Begin(batchSize, scheduledAttempts, initialPending);
        logger.AttachJsonlPathIfUnset(
            Path.Combine(jobDirectory, attemptDirectory, "run.jsonl"));
        logger.Info(
            $"{(resume is null ? "plan" : "resume plan")} tasks={tasks.Count} " +
            $"attempts={configuration.K} runs={plannedRuns} " +
            $"task-concurrency={configuration.N} preparation-concurrency={configuration.P} " +
            $"admission-order={(configuration.ShortestFirst ? "shortest-first" : "longest-first")}" +
            (configuration.K > 1 ? $" K={configuration.K}" : ""));
        logger.Info(
            $"run {(resume is null ? "created" : "resuming")} {attemptDirectory} under {jobDirectory}" +
            (configuration.K > 1 ? $" K={configuration.K}" : ""));

        IReadOnlyDictionary<string, RetainedResumeAttempt> resumeAttempts =
            resume?.Attempts.ToDictionary(item => item.Attempt.AttemptId, StringComparer.Ordinal)
            ?? new Dictionary<string, RetainedResumeAttempt>(StringComparer.Ordinal);
        using var preparationGate = new PreparationGate(
            configuration.P,
            logger.PreparationGateChanged);
        bool batchFinished = false;
        try
        {
            Parallel.ForEachAsync(
                scheduledAttempts.Select((attempt, index) => (attempt, index)),
                new ParallelOptions
                {
                    MaxDegreeOfParallelism = configuration.N,
                    CancellationToken = cancellationToken
                },
                async (item, trialCancellationToken) =>
            {
                TaskAttempt attempt = item.attempt;
                if (!batch.Admit(attempt.AttemptId))
                    return;
                HarborTask task = attempt.Task;
                int runNumber = item.index + 1;
                string prefix = FormatRunPrefix(
                    runNumber,
                    plannedRuns,
                    task,
                    attempt.AttemptNumber,
                    configuration.K,
                    configuration.K);
                string attemptSuffix = configuration.K > 1
                    ? $"__attempt-{attempt.AttemptNumber}"
                    : string.Empty;
                string trialDirectory = Path.Combine(
                    jobDirectory,
                    attemptDirectory,
                    $"{SanitizePathPart(task.TaskId)}__{task.SourceChecksum[..8]}{attemptSuffix}");
                int maximumTrialRetries = configuration.Retries.MaxAttempts ?? 1;
                RetainedResumeAttempt? resumeAttempt =
                    resumeAttempts.GetValueOrDefault(attempt.AttemptId);
                if (resumeAttempt is not null)
                {
                    if (!string.Equals(
                            Path.GetFullPath(trialDirectory),
                            Path.GetFullPath(resumeAttempt.TrialDirectory),
                            StringComparison.Ordinal))
                    {
                        throw new RunException(
                            $"resume trial path mismatch for {attempt.AttemptId}");
                    }
                    if (File.Exists(Path.Combine(trialDirectory, "result.json")) &&
                        !resumeAttempt.HasInvalidTerminalResult)
                    {
                        throw new RunException(
                            $"resume trial already has a terminal result: {trialDirectory}");
                    }
                    string archived = ResumeEvidenceArchiver.Archive(trialDirectory);
                    logger.Info(
                        $"{prefix} status=resume-evidence-archived path={archived}");
                }

                int initialTrialRetry = resumeAttempt?.TrialRetry ?? 0;
                decimal? totalCost = resumeAttempt?.TotalCost;
                bool firstExecution = true;
                for (int trialRetry = initialTrialRetry; ; trialRetry++)
                {
                    if (trialRetry > 0 && !firstExecution)
                    {
                        ArchiveTrialExecution(trialDirectory, trialRetry);
                    }
                    firstExecution = false;
                    string trialRetrySuffix = trialRetry > 0
                        ? $"__trial-retry-{trialRetry}"
                        : string.Empty;
                    string executionName =
                        $"{SanitizePathPart(task.TaskId)}{attemptSuffix}__{runId}{trialRetrySuffix}";
                    Directory.CreateDirectory(Path.Combine(trialDirectory, "agent"));
                    Directory.CreateDirectory(Path.Combine(trialDirectory, "artifacts"));
                    Directory.CreateDirectory(Path.Combine(trialDirectory, "verifier"));
                    string workspaceDirectory = Path.Combine(trialDirectory, "workspace");
                    Directory.CreateDirectory(workspaceDirectory);
                    string image = string.Empty;
                    bool removeAgentImage = false;
                    AgentExecutionRequest? agentRequest = null;
                    string? agentErrorType = null;
                    AgentQuotaFailure? trialQuota = null;
                    bool agentCompletedSuccessfully = false;
                    StageLogContext Stage(string stage) => new(
                        runNumber,
                        plannedRuns,
                        task.TaskId,
                        attempt.AttemptNumber,
                        trialRetry,
                        stage);
                    StageLogContext preparationStage = Stage("preparation");
                    var preparationDuration = Stopwatch.StartNew();
                    bool preparationCompleted = false;
                    StageLogContext agentStage = Stage("agent");
                    Stopwatch? agentDuration = null;
                    bool agentCompleted = false;

                    void CompleteExecutionStage(
                        string result,
                        string error,
                        string errorType)
                    {
                        if (!preparationCompleted)
                        {
                            preparationDuration.Stop();
                            logger.StageCompleted(
                                preparationStage,
                                preparationDuration.Elapsed,
                                result,
                                error,
                                errorType);
                            preparationCompleted = true;
                        }
                        else if (!agentCompleted && agentDuration is not null)
                        {
                            agentDuration.Stop();
                            logger.StageCompleted(
                                agentStage,
                                agentDuration.Elapsed,
                                result,
                                error,
                                errorType);
                            agentCompleted = true;
                        }
                    }

                    logger.StageStarted(preparationStage);
                    try
                    {
                        logger.Info($"{prefix} status=waiting-preparation");
                        agentRequest = await preparationGate.ExecuteAsync(
                            PreparationOperation.Agent,
                            new PreparationGateContext(
                                runNumber,
                                task.TaskId,
                                attempt.AttemptNumber,
                                trialRetry,
                                attempt.AttemptNumber),
                            async preparationCancellationToken =>
                            {
                                if (batch.IsStopped)
                                    throw new AgentExecutionException(
                                        "run paused after quota exhaustion", "QuotaPaused");
                                logger.Info($"{prefix} status=preparing-image");
                                using (var buildTimeout = CancellationTokenSource.CreateLinkedTokenSource(
                                           preparationCancellationToken))
                                {
                                    buildTimeout.CancelAfter(TimeSpan.FromSeconds(
                                        ResolveTimeoutSeconds(
                                            configuration.Timeouts.SetupSeconds,
                                            task.AgentBuildTimeoutSeconds,
                                            1800)));
                                    try
                                    {
                                        string requestedImage =
                                            BuildAgentImageName(executionName);
                                        image = await imagePreparer.PrepareAsync(
                                                task,
                                                Path.Combine(trialDirectory, "agent"),
                                                requestedImage,
                                                message => logger.Info($"{prefix} status={message}"),
                                                buildTimeout.Token,
                                                invocation.EffectiveVersion);
                                        removeAgentImage = string.Equals(
                                            image,
                                            requestedImage,
                                            StringComparison.Ordinal);
                                    }
                                    catch (OperationCanceledException) when (
                                        !preparationCancellationToken.IsCancellationRequested &&
                                        buildTimeout.IsCancellationRequested)
                                    {
                                        throw new AgentExecutionException(
                                            "agent image build exceeded its timeout",
                                            "AgentBuildTimeout");
                                    }
                                }
                                logger.Info($"{prefix} status=image-ready image={image}");
                                var request = new AgentExecutionRequest(
                                    task.TaskId,
                                    image,
                                    task.RootPath,
                                    workspaceDirectory,
                                    localNetwork?.NetworkName ?? "bridge",
                                    invocation with
                                    {
                                        Arguments = invocation.Arguments
                                            .Concat(BuildPromptArguments(
                                                File.ReadAllText(task.InstructionPath),
                                                configuration.Cli))
                                            .ToArray()
                                    },
                                    [],
                                    BuildAgentContainerName(executionName),
                                    TimeSpan.FromSeconds(ResolveTimeoutSeconds(
                                        configuration.Timeouts.AgentSeconds,
                                        task.AgentTimeoutSeconds,
                                        5400)),
                                    RetainWorkspace: configuration.RetainWorkspaces,
                                    AgentStarting: () => batch.AgentStarting(attempt.AttemptId),
                                    QuotaDetected: failure =>
                                    {
                                        trialQuota = failure;
                                        batch.Stop(failure, trialDirectory, attempt, configuration);
                                    });
                                logger.Info($"{prefix} status=preparing-workspace");
                                request = await PrepareWorkspaceAsync(request, preparationCancellationToken);
                                logger.Info($"{prefix} status=workspace-ready");
                                return request;
                            },
                            trialCancellationToken);
                        preparationDuration.Stop();
                        logger.StageCompleted(
                            preparationStage,
                            preparationDuration.Elapsed,
                            "completed");
                        preparationCompleted = true;
                        agentDuration = Stopwatch.StartNew();
                        logger.StageStarted(agentStage);

                        logger.Info($"{prefix} status=running-agent");
                        AgentExecutionOutcome agentOutcome =
                            await agentExecution.ExecuteWithInfrastructureRetryAsync(
                            agentRequest,
                            Path.Combine(trialDirectory, "agent"),
                            $"{task.TaskId}__{task.SourceChecksum[..8]}{attemptSuffix}",
                            maximumRetries: 1,
                            async (failedRequest, retryNumber, retryCancellationToken) =>
                            {
                                logger.Info(
                                    $"{prefix} status=agent-infrastructure-retry " +
                                    $"retry={retryNumber} reason=copilot-service");
                                string retryWorkspace = Path.Combine(
                                    trialDirectory,
                                    $"workspace-infrastructure-retry-{retryNumber}");
                                Directory.CreateDirectory(retryWorkspace);
                                AgentExecutionRequest retryRequest = failedRequest with
                                {
                                    WorkspaceDirectory = retryWorkspace,
                                    ContainerName = BuildAgentContainerName(
                                        $"{executionName}-retry-{retryNumber}")
                                };
                                await preparationGate.ExecuteAsync(
                                    PreparationOperation.AgentRetry,
                                    new PreparationGateContext(
                                        runNumber,
                                        task.TaskId,
                                        attempt.AttemptNumber,
                                        trialRetry,
                                        attempt.AttemptNumber,
                                        retryNumber),
                                    async prepareCancellationToken =>
                                    {
                                        retryRequest = await PrepareWorkspaceAsync(retryRequest, prepareCancellationToken);
                                        return true;
                                    },
                                    retryCancellationToken);
                                return retryRequest;
                            },
                            new FileInfrastructureRetrySink(trialDirectory),
                            trialCancellationToken);
                        AgentEvidenceSummary agentEvidence = agentOutcome.Summary;
                        agentRequest = agentOutcome.Request;
                        if (agentOutcome.TotalCost.HasValue)
                        {
                            totalCost = (totalCost ?? 0) + agentOutcome.TotalCost.Value;
                        }
                        File.Copy(
                            Path.Combine(trialDirectory, "agent", agentEvidence.PatchPath),
                            Path.Combine(trialDirectory, "artifacts", "model.patch"),
                            overwrite: true);
                        string cost = totalCost?.ToString(
                            "0.####",
                            System.Globalization.CultureInfo.InvariantCulture)
                            ?? "unknown";
                        logger.Info(
                            $"{prefix} status=agent-complete result={agentEvidence.Status} cost={cost}",
                            agentEvidence.Status == "failed"
                                ? agentEvidence.Error ?? "agent execution failed"
                                : null,
                            agentEvidence.Status == "failed"
                                ? agentEvidence.ErrorType ?? "AgentExecution"
                                : null);
                        if (agentEvidence.Status == "failed")
                        {
                            agentErrorType = agentEvidence.ErrorType ?? "AgentExecution";
                        }
                        else
                        {
                            agentCompletedSuccessfully = true;
                        }
                        agentDuration.Stop();
                        string agentResult = agentErrorType is null ? "completed" : "failed";
                        logger.StageCompleted(
                            agentStage,
                            agentDuration.Elapsed,
                            agentResult,
                            agentErrorType is null
                                ? null
                                : "agent execution did not complete successfully",
                            agentErrorType);
                        agentCompleted = true;
                    }
                    catch (OperationCanceledException exception)
                    {
                        CompleteExecutionStage(
                            "cancelled",
                            exception.Message,
                            "Cancellation");
                        throw;
                    }
                    catch (AgentExecutionException exception)
                    {
                        agentErrorType = exception.ErrorType;
                        CompleteExecutionStage(
                            "failed",
                            exception.Message,
                            exception.ErrorType);
                        File.WriteAllText(
                            Path.Combine(trialDirectory, "agent", "error.txt"),
                            exception.Message);
                        logger.Info(
                            $"{prefix} status=agent-failed error={exception.Message}",
                            exception.Message,
                            exception.ErrorType);
                    }
                    catch (CopilotAdapterException exception)
                    {
                        agentErrorType = "Invocation";
                        CompleteExecutionStage("failed", exception.Message, agentErrorType);
                        File.WriteAllText(Path.Combine(trialDirectory, "agent", "error.txt"), exception.Message);
                        logger.Info($"{prefix} status=local-provider-authorization-failed", exception.Message, agentErrorType);
                    }
                    catch (AgentImageException exception)
                    {
                        agentErrorType = "AgentImage";
                        CompleteExecutionStage("failed", exception.Message, agentErrorType);
                        File.WriteAllText(
                            Path.Combine(trialDirectory, "agent", "error.txt"),
                            exception.Message);
                        logger.Info(
                            $"{prefix} status=agent-failed error={exception.Message}",
                            exception.Message,
                            agentErrorType);
                    }
                    catch (ImagePullException exception)
                    {
                        agentErrorType = "ImagePull";
                        CompleteExecutionStage("failed", exception.Message, agentErrorType);
                        File.WriteAllText(
                            Path.Combine(trialDirectory, "agent", "error.txt"),
                            exception.Message);
                        logger.Info(
                            $"{prefix} status=agent-failed error={exception.Message}",
                            exception.Message,
                            agentErrorType);
                    }
                    catch (DockerImageException exception)
                    {
                        agentErrorType = "DockerImage";
                        CompleteExecutionStage("failed", exception.Message, agentErrorType);
                        File.WriteAllText(
                            Path.Combine(trialDirectory, "agent", "error.txt"),
                            exception.Message);
                        logger.Info(
                            $"{prefix} status=agent-failed error={exception.Message}",
                            exception.Message,
                            agentErrorType);
                    }
                    string taskStatus = "agent-failed";
                    string? patch = null;
                    string sourceDirectory = ResolveVerifierSource(task);
                    string? verifierError = "agent execution did not produce a patch";
                    string? verifierErrorType = null;
                    int verifierRetry = 0;
                    string? agentPatchPath = Path.Combine(trialDirectory, "agent", "patch.diff");
                    if (File.Exists(agentPatchPath))
                    {
                        patch = File.ReadAllText(agentPatchPath);
                    }

                    bool quotaRejected = agentErrorType is AgentQuotaFailure.ErrorType or "QuotaPaused";
                    bool backendTerminal = agentErrorType?.StartsWith("Kubernetes", StringComparison.Ordinal) == true;
                    if (!quotaRejected && !backendTerminal && ShouldRunVerifier(patch))
                    {
                        StageLogContext verifierStage = Stage("verifier");
                        var verifierDuration = Stopwatch.StartNew();
                        string verifierStageResult = "failed";
                        string? verifierStageError = null;
                        string? verifierStageErrorType = null;
                        logger.StageStarted(verifierStage);
                        try
                        {
                            string verifierDirectory = Path.Combine(trialDirectory, "verifier");
                            string artifactsDirectory = Path.Combine(trialDirectory, "artifacts");
                            File.Copy(
                                agentPatchPath!,
                                Path.Combine(artifactsDirectory, "model.patch"),
                                overwrite: true);
                            VerifierRetryOutcome verifierOutcome =
                                await ExecuteVerifierWithRetryAsync(
                                    async (currentVerifierRetry, verifierCancellationToken) =>
                                    {
                                        logger.Info($"{prefix} status=running-verifier");
                                        Directory.CreateDirectory(verifierDirectory);
                                        string? verifierImage = null;
                                        IAsyncDisposable? verifierLease = null;
                                        try
                                        {
                                            string verifierRetrySuffix = currentVerifierRetry > 0
                                                ? $"__verifier-retry-{currentVerifierRetry}"
                                                : string.Empty;
                                            (PristineVerifierService Service, PreparedVerifierRun Prepared)
                                                preparedVerifier = await preparationGate.ExecuteAsync(
                                                    PreparationOperation.Verifier,
                                                    new PreparationGateContext(
                                                        runNumber,
                                                        task.TaskId,
                                                        attempt.AttemptNumber,
                                                        trialRetry,
                                                        attempt.AttemptNumber,
                                                        currentVerifierRetry),
                                                    async preparationCancellationToken =>
                                                    {
                                                        if (verifierPreparation is not null)
                                                        {
                                                            VerifierPreparation selected =
                                                                await verifierPreparation.PrepareAsync(
                                                                    new VerifierPreparationRequest(
                                                                        task, workspaceDirectory, trialDirectory,
                                                                        verifierDirectory, artifactsDirectory, patch!,
                                                                        TimeSpan.FromSeconds(ResolveTimeoutSeconds(
                                                                            configuration.Timeouts.VerifierSeconds,
                                                                            task.VerifierTimeoutSeconds, 1800)),
                                                                        currentVerifierRetry),
                                                                    preparationCancellationToken);
                                                            verifierLease = selected.Lease;
                                                            return (selected.Service, selected.Prepared);
                                                        }
                                                        verifierImage = await PrepareVerifierImageAsync(
                                                            task,
                                                            trialDirectory,
                                                            $"{runId}{attemptSuffix}{trialRetrySuffix}" +
                                                            verifierRetrySuffix,
                                                            logger,
                                                            prefix,
                                                            ResolveTimeoutSeconds(
                                                                configuration.Timeouts.SetupSeconds,
                                                                task.VerifierBuildTimeoutSeconds,
                                                                1800),
                                                            preparationCancellationToken);
                                                        PristineVerifierService verifierService =
                                                            verifierImage is null
                                                                ? verifier
                                                                : new PristineVerifierService(
                                                                    new FilePristineWorkspaceFactory(),
                                                                    new RetainingPatchApplier(),
                                                                    new DockerVerifierRunner());
                                                        var verifierRequest = new VerifierRequest(
                                                            task.TaskId,
                                                            sourceDirectory,
                                                            workspaceDirectory,
                                                            verifierImage is null ? "bridge" : "none",
                                                            [new VerifierCommand(
                                                            verifierImage is null
                                                                ? "tests"
                                                                : "grader",
                                                            verifierImage is null
                                                                ? VerifierCommandFor(task.Language)
                                                                : "/tests/test.sh",
                                                            TimeSpan.FromSeconds(
                                                                ResolveTimeoutSeconds(
                                                                    configuration.Timeouts.VerifierSeconds,
                                                                    task.VerifierTimeoutSeconds,
                                                                    1800)))],
                                                            [],
                                                            [],
                                                            verifierImage,
                                                            verifierDirectory,
                                                            artifactsDirectory);
                                                        PreparedVerifierRun prepared =
                                                            await verifierService.PrepareAsync(
                                                                verifierRequest,
                                                                patch!,
                                                                verifierDirectory,
                                                                preparationCancellationToken);
                                                        return (verifierService, prepared);
                                                    },
                                                    verifierCancellationToken);
                                            TrialResult verified = await preparedVerifier.Service.VerifyPreparedAsync(
                                                preparedVerifier.Prepared,
                                                verifierCancellationToken);
                                            if (verifierLease is IVerifierAcceptanceLease acceptance)
                                                await acceptance.AcceptAsync(verifierCancellationToken);
                                            return verified;
                                        }
                                        finally
                                        {
                                            if (verifierLease is not null)
                                                await verifierLease.DisposeAsync();
                                            if (verifierImage is not null)
                                                CleanupVerifierImage(verifierImage, logger, prefix);
                                        }
                                    },
                                    (nextRetry, exception, _) =>
                                    {
                                        logger.Info(
                                            $"{prefix} status=verifier-failed " +
                                            $"error={exception.Message}",
                                            exception.Message,
                                            exception.ErrorType);
                                        ArchiveVerifierExecution(trialDirectory, nextRetry);
                                        verifierRetry = nextRetry;
                                        logger.Info(
                                            $"{prefix} status=verifier-retry retry={nextRetry} " +
                                            $"reason={exception.ErrorType}");
                                        return Task.CompletedTask;
                                    },
                                    maximumTrialRetries,
                                    configuration.Retries.BackoffSeconds,
                                    trialCancellationToken);
                            verifierRetry = verifierOutcome.RetryCount;
                            TrialResult verification = verifierOutcome.Result;
                            taskStatus = verification.Status;
                            verifierStageResult = taskStatus;
                            verifierError = null;
                            if (verification.Metrics is { } metrics)
                            {
                                logger.Info(
                                    $"{prefix} status=verifier-complete result={taskStatus} " +
                                    $"pass@1={metrics.PassAt} f2p={metrics.F2pPercent:0.##}% " +
                                    $"p2p={metrics.P2pPercent:0.##}%");
                            }
                            else
                            {
                                logger.Info(
                                    $"{prefix} status=verifier-complete result={taskStatus} " +
                                    "metrics=unavailable");
                            }
                        }
                        catch (VerifierExecutionException exception)
                        {
                            verifierError = exception.Message;
                            verifierErrorType = exception.ErrorType;
                            verifierStageError = exception.Message;
                            verifierStageErrorType = exception.ErrorType;
                            logger.Info(
                                $"{prefix} status=verifier-failed error={verifierError}",
                                verifierError,
                                exception.ErrorType);
                        }
                        finally
                        {
                            verifierDuration.Stop();
                            logger.StageCompleted(
                                verifierStage,
                                verifierDuration.Elapsed,
                                trialCancellationToken.IsCancellationRequested
                                    ? "cancelled"
                                    : verifierStageResult,
                                verifierStageError,
                                verifierStageErrorType);
                        }
                    }
                    else
                    {
                        StageLogContext verifierStage = Stage("verifier");
                        logger.StageStarted(verifierStage);
                        logger.StageCompleted(
                            verifierStage,
                            TimeSpan.Zero,
                            "skipped",
                            verifierError,
                            "AgentExecution");
                        logger.Info(
                            $"{prefix} status=verifier-skipped reason={verifierError}",
                            verifierError,
                            "AgentExecution");
                    }
                    StageLogContext cleanupStage = Stage("cleanup");
                    var cleanupDuration = Stopwatch.StartNew();
                    logger.StageStarted(cleanupStage);
                    logger.Info($"{prefix} status=cleaning-up");
                    string? workspaceCleanupError = null;
                    if (!configuration.RetainWorkspaces && !quotaRejected)
                    {
                        try
                        {
                            if (agentRequest is not null)
                            {
                                await PrepareWorkspacesForCleanupAsync(
                                    trialDirectory,
                                    agentRequest,
                                    BuildAgentContainerName(executionName),
                                    workspacePreparer,
                                    trialCancellationToken);
                            }
                            CleanupWorkspaceDirectories(trialDirectory);
                        }
                        catch (Exception exception) when (
                            exception is AgentExecutionException or
                            IOException or
                            UnauthorizedAccessException)
                        {
                            workspaceCleanupError = exception.Message;
                            logger.Info(
                                $"{prefix} status=workspace-cleanup-failed error={exception.Message}",
                                exception.Message,
                                "WorkspaceCleanup");
                        }
                        catch (OperationCanceledException exception)
                        {
                            cleanupDuration.Stop();
                            logger.StageCompleted(
                                cleanupStage,
                                cleanupDuration.Elapsed,
                                "cancelled",
                                exception.Message,
                                "Cancellation");
                            throw;
                        }
                    }
                    bool workspaceRetained = HasWorkspaceDirectories(trialDirectory);
                    if (!quotaRejected)
                        logger.Info($"{prefix} status=complete result={taskStatus}");
                    var result = new
                    {
                        status = taskStatus,
                        taskRoot = resolvedRoot,
                        taskId = task.TaskId,
                        attempt = attempt.AttemptNumber,
                        taskManifest = Path.Combine(task.RootPath, "task.toml"),
                        datasetManifest,
                        agentImage = image,
                        agentWorkspace = Directory.Exists(workspaceDirectory)
                            ? workspaceDirectory
                            : null,
                        workspaceRetained,
                        workspaceCleanupError,
                        trialRetry,
                        verifierRetry,
                        totalCost,
                        verifierError,
                        errorType = verifierErrorType ?? agentErrorType
                    };
                    if (!quotaRejected)
                    {
                        AtomicFile.Replace(
                            Path.Combine(trialDirectory, "result.json"),
                            JsonSerializer.Serialize(result, JsonOptions));
                    }
                    if (removeAgentImage)
                    {
                        try
                        {
                            await imagePreparer.RemoveImageAsync(
                                image,
                                CancellationToken.None);
                            logger.Info(
                                $"{prefix} status=agent-image-cleaned image={image}");
                        }
                        catch (AgentImageException exception)
                        {
                            logger.Info(
                                $"{prefix} status=agent-image-cleanup-failed " +
                                $"error={exception.Message}",
                                exception.Message,
                                "AgentImageCleanup");
                        }
                    }
                    cleanupDuration.Stop();
                    logger.StageCompleted(
                        cleanupStage,
                        cleanupDuration.Elapsed,
                        workspaceCleanupError is null ? "completed" : "failed",
                        workspaceCleanupError,
                        workspaceCleanupError is null ? null : "WorkspaceCleanup");
                    if (quotaRejected)
                    {
                        batch.Reject(trialDirectory, attempt, configuration, trialQuota);
                        logger.Info($"{prefix} status=quota-rejected");
                        break;
                    }
                    if (batch.IsStopped || !ShouldRetryTrial(
                            taskStatus,
                            agentErrorType,
                            agentCompletedSuccessfully,
                            trialRetry,
                            maximumTrialRetries,
                            trialCancellationToken))
                    {
                        batch.Accept(attempt.AttemptId);
                        break;
                    }

                    int nextRetry = trialRetry + 1;
                    logger.Info(
                        $"{prefix} status=trial-retry retry={nextRetry} " +
                        $"reason={agentErrorType}");
                    if (configuration.Retries.BackoffSeconds is > 0)
                    {
                        await Task.Delay(
                            TimeSpan.FromSeconds(configuration.Retries.BackoffSeconds.Value),
                            trialCancellationToken);
                    }
                }
            }).GetAwaiter().GetResult();

            int remaining = initialPending - batch.Summary.Accepted.Count;
            string batchStatus = batch.Finish(remaining);
            BatchInvocation summary = batch.Summary;
            logger.Info(
                $"batch status={batchStatus} requested={batchSize?.ToString() ?? "all"} " +
                $"admitted={summary.Admitted.Count} started={summary.AgentStarted.Count} " +
                $"accepted={summary.Accepted.Count} rejected={batch.RejectedCount} pending={remaining}");
            batchFinished = true;
            return new RunResult(
                batchStatus,
                resolvedRoot,
                datasetManifest,
                tasks.Count,
                resolvedOutput,
                jobDirectory,
                attemptDirectory);
        }
        finally
        {
            if (!batchFinished)
                batch.Finish(initialPending - batch.Summary.Accepted.Count,
                    cancelled: cancellationToken.IsCancellationRequested,
                    failed: !cancellationToken.IsCancellationRequested);
        }
    }

    internal static bool ShouldRetryTrial(
        string taskStatus,
        string? agentErrorType,
        bool agentCompletedSuccessfully,
        int completedRetries,
        int maximumRetries,
        CancellationToken cancellationToken = default) =>
        !cancellationToken.IsCancellationRequested &&
        !agentCompletedSuccessfully &&
        !string.Equals(taskStatus, "passed", StringComparison.OrdinalIgnoreCase) &&
        !string.IsNullOrWhiteSpace(agentErrorType) &&
        !string.Equals(agentErrorType, "Invocation", StringComparison.Ordinal) &&
        !string.Equals(agentErrorType, "AgentTimeout", StringComparison.Ordinal) &&
        !string.Equals(agentErrorType, "AgentUnfinished", StringComparison.Ordinal) &&
        !string.Equals(agentErrorType, AgentQuotaFailure.ErrorType, StringComparison.Ordinal) &&
        !string.Equals(agentErrorType, "QuotaPaused", StringComparison.Ordinal) &&
        agentErrorType?.StartsWith("Kubernetes", StringComparison.Ordinal) != true &&
        !IsVerifierError(agentErrorType) &&
        completedRetries < maximumRetries;

    internal static bool ShouldRetryVerifier(
        string? errorType,
        int completedRetries,
        int maximumRetries,
        CancellationToken cancellationToken = default) =>
        !cancellationToken.IsCancellationRequested &&
        IsVerifierError(errorType) &&
        errorType?.StartsWith("VerifierKubernetes", StringComparison.Ordinal) != true &&
        completedRetries < maximumRetries;

    internal static async Task<VerifierRetryOutcome> ExecuteVerifierWithRetryAsync(
        Func<int, CancellationToken, Task<TrialResult>> execute,
        Func<int, VerifierExecutionException, CancellationToken, Task> beforeRetry,
        int maximumRetries,
        int? backoffSeconds,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(execute);
        ArgumentNullException.ThrowIfNull(beforeRetry);
        if (maximumRetries < 0)
            throw new ArgumentOutOfRangeException(nameof(maximumRetries));
        if (backoffSeconds is < 0)
            throw new ArgumentOutOfRangeException(nameof(backoffSeconds));

        for (int retry = 0; ; retry++)
        {
            try
            {
                return new VerifierRetryOutcome(
                    await execute(retry, cancellationToken),
                    retry);
            }
            catch (VerifierExecutionException exception) when (
                ShouldRetryVerifier(
                    exception.ErrorType,
                    retry,
                    maximumRetries,
                    cancellationToken))
            {
                int nextRetry = retry + 1;
                await beforeRetry(nextRetry, exception, cancellationToken);
                if (backoffSeconds is > 0)
                {
                    await Task.Delay(
                        TimeSpan.FromSeconds(backoffSeconds.Value),
                        cancellationToken);
                }
            }
        }
    }

    private static bool IsVerifierError(string? errorType) =>
        errorType?.StartsWith("Verifier", StringComparison.Ordinal) == true;

    internal static void ArchiveVerifierExecution(string trialDirectory, int retryNumber)
    {
        string verifierDirectory = Path.Combine(trialDirectory, "verifier");
        if (!Directory.Exists(verifierDirectory))
        {
            throw new DirectoryNotFoundException(
                $"verifier evidence directory does not exist: {verifierDirectory}");
        }

        string retryDirectory = Path.Combine(
            trialDirectory,
            "verifier-retries",
            $"retry-{retryNumber}");
        if (Directory.Exists(retryDirectory))
        {
            throw new IOException(
                $"verifier retry evidence already exists: {retryDirectory}");
        }

        Directory.CreateDirectory(Path.GetDirectoryName(retryDirectory)!);
        Directory.Move(verifierDirectory, retryDirectory);
    }

    internal static void ArchiveTrialExecution(string trialDirectory, int retryNumber)
    {
        string retriesDirectory = Path.Combine(trialDirectory, "trial-retries");
        string retryDirectory = Path.Combine(retriesDirectory, $"retry-{retryNumber}");
        Directory.CreateDirectory(retryDirectory);

        foreach (string entry in Directory.EnumerateFileSystemEntries(trialDirectory).ToArray())
        {
            if (string.Equals(entry, retriesDirectory, StringComparison.Ordinal))
            {
                continue;
            }

            string destination = Path.Combine(retryDirectory, Path.GetFileName(entry));
            if (Directory.Exists(entry))
            {
                Directory.Move(entry, destination);
            }
            else
            {
                File.Move(entry, destination);
            }
        }

        string resultPath = Path.Combine(retryDirectory, "result.json");
        string archivedWorkspace = Path.Combine(retryDirectory, "workspace");
        if (Directory.Exists(archivedWorkspace) &&
            File.Exists(resultPath) &&
            JsonNode.Parse(File.ReadAllText(resultPath)) is JsonObject result)
        {
            result["agentWorkspace"] = archivedWorkspace;
            File.WriteAllText(resultPath, result.ToJsonString(JsonOptions));
        }
    }

    internal static void CleanupWorkspaceDirectories(string trialDirectory)
    {
        foreach (string workspace in WorkspaceDirectories(trialDirectory))
        {
            Directory.Delete(workspace, recursive: true);
            string home = workspace + "-home";
            if (Directory.Exists(home))
                Directory.Delete(home, recursive: true);
        }
    }

    private static async Task PrepareWorkspacesForCleanupAsync(
        string trialDirectory,
        AgentExecutionRequest request,
        string executionName,
        IAgentWorkspacePreparer preparer,
        CancellationToken cancellationToken)
    {
        int workspaceNumber = 0;
        foreach (string directory in WorkspaceDirectories(trialDirectory))
        {
            workspaceNumber++;
            await preparer.PrepareForHostCleanupAsync(
                request with
                {
                    WorkspaceDirectory = directory,
                    ContainerName = $"{executionName}-workspace-{workspaceNumber}"
                },
                cancellationToken);
        }
    }

    private static bool HasWorkspaceDirectories(string trialDirectory) =>
        WorkspaceDirectories(trialDirectory).Count > 0;

    private static IReadOnlyList<string> WorkspaceDirectories(string trialDirectory) =>
        Directory.EnumerateDirectories(trialDirectory)
            .Where(directory =>
            {
                string? name = Path.GetFileName(directory);
                return name == "workspace" ||
                    name?.StartsWith(
                        "workspace-infrastructure-retry-",
                        StringComparison.Ordinal) == true &&
                    !name.EndsWith("-home", StringComparison.Ordinal);
            })
            .Order(StringComparer.Ordinal)
            .ToArray();

    internal static string ResolveVerifierSource(HarborTask task)
    {
        string appDirectory = Path.Combine(task.RootPath, "environment", "app");
        return Directory.Exists(appDirectory) ? appDirectory : task.RootPath;
    }

    internal static string VerifierCommandFor(string language) =>
        language.Trim().ToLowerInvariant() switch
        {
            "go" => "go test ./...",
            "python" or "python3" => "python -m pytest",
            "javascript" or "typescript" or "node" => "npm test",
            _ => "true"
        };

    internal static async Task<string?> PrepareVerifierImageAsync(
        HarborTask task,
        string trialDirectory,
        string runId,
        WharfLogger logger,
        string prefix,
        double timeoutSeconds,
        CancellationToken cancellationToken)
    {
        string context = Path.Combine(task.RootPath, "tests");
        string dockerfile = Path.Combine(context, "Dockerfile");
        if (!File.Exists(dockerfile))
        {
            return null;
        }

        string image = BuildVerifierImageName(task.TaskId, runId);
        logger.Info($"{prefix} status=preparing-verifier-image image={image}");
        var startInfo = new ProcessStartInfo("docker")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (string argument in new[] { "image", "build", "--file", dockerfile, "--tag", image, context })
        {
            startInfo.ArgumentList.Add(argument);
        }
        using Process process = Process.Start(startInfo)
            ?? throw new VerifierExecutionException(
                "Docker verifier image process could not be started",
                "VerifierBuild");
        Task<string> outputTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
        Task<string> errorTask = process.StandardError.ReadToEndAsync(cancellationToken);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException) when (
            !cancellationToken.IsCancellationRequested &&
            timeout.IsCancellationRequested)
        {
            process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync(CancellationToken.None);
            string timedOutOutput = await outputTask;
            string timedOutError = await errorTask;
            File.WriteAllText(
                Path.Combine(trialDirectory, "verifier", "image-build.log"),
                timedOutOutput + timedOutError);
            throw new VerifierExecutionException(
                "verifier image build exceeded its timeout",
                "VerifierBuildTimeout");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync(CancellationToken.None);
            throw;
        }

        string output = await outputTask;
        string error = await errorTask;
        File.WriteAllText(Path.Combine(trialDirectory, "verifier", "image-build.log"), output + error);
        if (process.ExitCode != 0)
        {
            throw new VerifierExecutionException(
                $"Docker verifier image build failed: " +
                $"{(string.IsNullOrWhiteSpace(error) ? output : error).Trim()}",
                "VerifierBuild");
        }

        DockerRunCleanup.RegisterImage(image);
        logger.Info($"{prefix} status=verifier-image-ready image={image}");
        return image;
    }

    private static string FormatRunPrefix(
        int runNumber,
        int totalRuns,
        HarborTask task,
        int attempt,
        int attempts,
        int k)
    {
        var parts = new List<string>();
        if (totalRuns > 1)
        {
            parts.Add($"run={runNumber:D3}/{totalRuns:D3}");
        }

        parts.Add($"task={ShortTaskName(task.TaskId)}");
        if (attempts > 1)
        {
            parts.Add($"attempt={attempt}/{attempts}");
        }
        if (k > 1)
        {
            parts.Add($"K={k}");
        }

        return string.Join(' ', parts);
    }

    private static string ShortTaskName(string taskId) =>
        taskId.Length <= 32 ? taskId : taskId[..32];

    internal static string BuildJobDirectoryName(
        string model,
        string effort,
        string requestedVersion,
        string? effectiveVersion,
        string cli = "copilot")
    {
        _ = AgentCli.For(cli);
        string effectiveEffort = cli == "copilot"
            ? RunConfigurationResolver.ResolveEffectiveEffort(model, effort)
            : effort;
        return $"{cli}-{model}-{effectiveEffort}-" +
               $"{effectiveVersion ?? requestedVersion}";
    }

    private static CopilotInvocation PrepareInvocation(RunConfiguration configuration)
    {
        CopilotAdapter adapter = new(
            new NpmRegistryCopilotCliProbe(cli: configuration.Cli),
            executable: configuration.Cli,
            cli: configuration.Cli);
        (CopilotCredentialSource credentialSource, string? configuredCredential) =
            ResolveCredential(
                configuration.Credentials,
                configuration.Cli,
                Environment.GetEnvironmentVariable("CODEX_HOME"),
                localProvider: configuration.LocalProvider is not null);
        CopilotInvocation invocation = adapter.PrepareAsync(
            new CopilotAdapterOptions(
                configuration.CliVersion,
                configuration.Model,
                configuration.Effort,
                configuration.Effort,
                [],
                credentialSource,
                [],
                new HashSet<string>(StringComparer.Ordinal),
                configuration.LocalProvider),
            CancellationToken.None).GetAwaiter().GetResult();
        return configuredCredential is null
            ? invocation
            : invocation with { CredentialValue = configuredCredential };
    }

    internal static (CopilotCredentialSource Source, string? Value) ResolveCredential(
        SecretSettings credentials,
        string cli = "copilot",
        string? codexHome = null,
        bool localProvider = false)
    {
        AgentCli selected = AgentCli.For(cli);
        if (localProvider)
        {
            if (cli != "copilot")
                throw new CopilotAdapterException("local providers require Copilot CLI");
            return (new CopilotCredentialSource(
                CopilotCredentialSourceKind.File, "~/.wharf/copilot-local-provider"), null);
        }
        if (cli == "codex")
            return (new CopilotCredentialSource(
                CopilotCredentialSourceKind.File,
                string.IsNullOrWhiteSpace(codexHome)
                    ? "~/.codex/auth.json"
                    : Path.Combine(codexHome, "auth.json")), null);
        if (cli == "claude")
            return (new CopilotCredentialSource(
                CopilotCredentialSourceKind.File, $"~/.wharf/{cli}"), null);
        string? configuredCredential =
            new[] { credentials.Token, credentials.ApiKey, credentials.Password }
                .FirstOrDefault(value => !string.IsNullOrWhiteSpace(value));
        return configuredCredential is null
            ? (new CopilotCredentialSource(
                CopilotCredentialSourceKind.File,
                "~/.wharf/copilot"), null)
            : (new CopilotCredentialSource(
                CopilotCredentialSourceKind.Environment,
                selected.CredentialVariable), configuredCredential);
    }

    internal static double ResolveTimeoutSeconds(
        int? configuredSeconds,
        double? taskSeconds,
        double defaultSeconds) =>
        configuredSeconds ?? taskSeconds ?? defaultSeconds;

    internal static string CreateAttemptDirectory(string jobDirectory, string prefix)
    {
        for (int attempt = 1; ; attempt++)
        {
            string name = $"{prefix}-{attempt}";
            string path = Path.Combine(jobDirectory, name);
            if (!Directory.Exists(path))
            {
                Directory.CreateDirectory(path);
                return name;
            }
        }
    }

    private static string SanitizePathPart(string value)
    {
        var invalidCharacters = new HashSet<char>(Path.GetInvalidFileNameChars());
        return new string(value.Select(character =>
            invalidCharacters.Contains(character) ? '_' : character).ToArray());
    }

    internal static string BuildPromptArgument(string prompt) =>
        $"--prompt={prompt}";

    internal static IReadOnlyList<string> BuildPromptArguments(string prompt, string cli) =>
        cli is "claude" or "codex" ? ["--", prompt] : [BuildPromptArgument(prompt)];

    internal static bool ShouldRunVerifier(string? patch) =>
        !string.IsNullOrWhiteSpace(patch);

    internal static string BuildAgentImageName(string executionName) =>
        $"agent-{executionName}:latest";

    internal static string BuildAgentContainerName(string executionName) =>
        $"agent-{executionName}";

    internal static string BuildVerifierImageName(string taskId, string runId) =>
        $"verifier-{SanitizePathPart(taskId)}__{runId}:latest";

    internal static IReadOnlyList<string> BuildVerifierImageCleanupArguments(
        IEnumerable<string> images) =>
        [
            "image", "rm",
            .. images
                .Where(image => !string.IsNullOrWhiteSpace(image))
                .Distinct(StringComparer.Ordinal)
                .Order(StringComparer.Ordinal)
        ];

    internal static void CleanupVerifierImage(
        string image,
        WharfLogger logger,
        string prefix)
    {
        IReadOnlyList<string> arguments =
            BuildVerifierImageCleanupArguments([image]);
        try
        {
            var startInfo = new ProcessStartInfo("docker")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            foreach (string argument in arguments)
                startInfo.ArgumentList.Add(argument);

            using Process process = Process.Start(startInfo)
                ?? throw new IOException(
                    "Docker verifier image cleanup process could not be started");
            string output = process.StandardOutput.ReadToEnd();
            string error = process.StandardError.ReadToEnd();
            process.WaitForExit();
            if (process.ExitCode != 0)
            {
                throw new IOException(
                    string.IsNullOrWhiteSpace(error)
                        ? output.Trim()
                        : error.Trim());
            }

            logger.Info($"{prefix} status=verifier-image-cleaned image={image}");
            DockerRunCleanup.ForgetImage(image);
        }
        catch (IOException exception)
        {
            logger.Info(
                $"{prefix} status=verifier-image-cleanup-failed error={exception.Message}",
                exception.Message,
                "VerifierImageCleanup");
        }
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true
    };
}

public sealed class RunException(string message) : Exception(message);
