using System.CommandLine;
using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;
using Wharf.Configuration;
using Wharf.Build;
using Wharf.Agent;
using Wharf.Copilot;
using Wharf.ExitCodes;
using Wharf.Host;
using Wharf.Logging;
using Wharf.Image;
using Wharf.Reporting;
using Wharf.Run;
using Wharf.Smoke;
using Wharf.Recovery;
using Wharf.Tasks;
using Wharf.Versioning;
using Wharf.Verifier;
using CliCommand = System.CommandLine.Command;

namespace Wharf.Command;

public static class CommandTree
{
    public static RootCommand Create(
        WharfConfiguration configuration,
        CancellationToken cancellationToken = default)
    {
        var root = new RootCommand("Run trustworthy software evaluations on customer-owned infrastructure.");
        var quiet = new Option<bool>("--quiet") { Description = "Suppress non-error output." };
        var verbose = new Option<bool>("--verbose") { Description = "Enable verbose output." };
        verbose.Aliases.Add("-v");
        var veryVerbose = new Option<bool>("-vv") { Description = "Show each registry rate-limit retry." };
        var diagnostic = new Option<bool>("-vvv") { Description = "Show redacted subprocess diagnostics." };
        var logFormat = new Option<string>("--log-format")
        {
            Description = "Log format: text or json.",
            DefaultValueFactory = _ => configuration.LogFormat
        };
        root.Options.Add(quiet);
        root.Options.Add(verbose);
        root.Options.Add(veryVerbose);
        root.Options.Add(diagnostic);
        root.Options.Add(logFormat);

        root.SetAction(parseResult =>
        {
            if (parseResult.GetValue(quiet))
            {
                configuration = configuration with { Quiet = true };
            }

            int selectedVerbosity = parseResult.GetValue(diagnostic) ? 3 :
                parseResult.GetValue(veryVerbose) ? 2 :
                parseResult.GetValue(verbose) ? 1 : configuration.Verbosity;
            configuration = configuration with { Verbosity = selectedVerbosity };

            string? selectedFormat = parseResult.GetValue(logFormat);
            if (!string.IsNullOrWhiteSpace(selectedFormat))
            {
                configuration = configuration with { LogFormat = selectedFormat };
            }

            using var logger = WharfLogger.Create(configuration);
            logger.Info($"wharf {WharfVersion.Current}");
            return ExitCode.Success.Value;
        });

        root.Subcommands.Add(CreateVersionCommand());
        root.Subcommands.Add(CreateCompletionsCommand());
        root.Subcommands.Add(CreatePrebuildCommand(() => configuration, cancellationToken));
        root.Subcommands.Add(CreateRunCommand(configuration, logFormat, cancellationToken));
        root.Subcommands.Add(CreateResumeCommand(configuration, cancellationToken));
        root.Subcommands.Add(CreateProgressCommand());
        root.Subcommands.Add(CreateCheckCommand());
        root.Subcommands.Add(CreateSmokeCommand(() => configuration, cancellationToken));
        root.Subcommands.Add(CreateAnalyticsCommand());

        return root;
    }

    private static CliCommand CreateCheckCommand()
    {
        var command = new CliCommand("check", "Validate the host and Docker prerequisites.");
        var allowUnsupported = new Option<bool>("--allow-unsupported-host")
        {
            Description = "Continue past platform classification failures with a warning."
        };
        var json = new Option<bool>("--json") { Description = "Render the report as JSON." };
        command.Options.Add(allowUnsupported);
        command.Options.Add(json);
        command.SetAction(parseResult =>
        {
            var docker = new DockerProbe();
            HostCheckReport report = new HostCheckService(
                [new PlatformProbe(), docker, new CapacityProbe(docker)])
                .Check(new HostCheckOptions(parseResult.GetValue(allowUnsupported)));
            if (parseResult.GetValue(json))
            {
                Console.WriteLine(JsonSerializer.Serialize(report, new JsonSerializerOptions
                {
                    PropertyNamingPolicy = JsonNamingPolicy.CamelCase
                }));
            }
            else
            {
                foreach (HostCheck check in report.Checks)
                {
                    Console.WriteLine($"{(check.Passed ? "PASS" : "FAIL")} {check.Name}: {check.Detail}");
                }
            }

            return report.ExitCode;
        });
        return command;
    }

    private static CliCommand CreatePrebuildCommand(
        Func<WharfConfiguration> getConfiguration, CancellationToken cancellationToken)
    {
        var command = new CliCommand("prebuild", "Warm task, CLI, agent and verifier image caches before running benchmarks.");
        var tasks = new Option<string>("--tasks")
        {
            Description = "Directory containing the dataset.toml or task.toml directories.",
            DefaultValueFactory = _ => Path.Combine(Directory.GetCurrentDirectory(), "tasks")
        };
        var verbose = new Option<bool>("--verbose") { Description = "Show image preparation details." };
        verbose.Aliases.Add("-v");
        var p = new Option<int?>("-p") { Description = "Agent and verifier preparation concurrency (default: 4)." };
        var cliVersion = CreateCliVersionOption();
        var cli = CreateCliOption();
        command.Options.Add(tasks);
        command.Options.Add(verbose);
        command.Options.Add(p);
        command.Options.Add(cliVersion);
        command.Options.Add(cli);
        command.SetAction(parseResult =>
        {
            try
            {
                WharfConfiguration configuration = getConfiguration() with
                {
                    Verbosity = Math.Max(
                        getConfiguration().Verbosity,
                        parseResult.GetValue(verbose) ? 1 : 0)
                };
                using WharfLogger logger = WharfLogger.Create(configuration);
                string? taskRoot = parseResult.GetValue(tasks);
                if (string.IsNullOrWhiteSpace(taskRoot))
                    throw new BuildException("prebuild task directory is required");
                RunConfiguration buildConfiguration = RunConfigurationResolver.Resolve(
                    UserConfigurationLoader.Load(),
                    new RunConfigurationOverrides(
                        N: int.MaxValue, P: parseResult.GetValue(p),
                        CliVersion: parseResult.GetValue(cliVersion),
                        Cli: parseResult.GetValue(cli)),
                    new Dictionary<string, string?>
                    {
                        ["P"] = Environment.GetEnvironmentVariable("P"),
                        ["WHARF_P"] = Environment.GetEnvironmentVariable("WHARF_P"),
                        ["WHARF_CONTAINER_CPUS"] = Environment.GetEnvironmentVariable("WHARF_CONTAINER_CPUS"),
                        ["WHARF_CLI"] = Environment.GetEnvironmentVariable("WHARF_CLI"),
                        ["WHARF_CLI_VERSION"] = Environment.GetEnvironmentVariable("WHARF_CLI_VERSION"),
                        ["CLI_VERSION"] = Environment.GetEnvironmentVariable("CLI_VERSION")
                    });
                RunConfigurationValidator.Validate(buildConfiguration);
                BuildResult result = new BuildService(
                    imagePreparer: new DockerAgentImagePreparer(
                        progress: message => logger.Info(message), cli: buildConfiguration.Cli)).Execute(
                    taskRoot,
                    logger, buildConfiguration.P, buildConfiguration.CliVersion, cancellationToken,
                    buildConfiguration.Cli);
                Console.WriteLine(
                    $"complete tasks={result.TaskCount} prepared={result.PreparedCount} " +
                    $"built={result.BuiltCount} verifier-prepared={result.VerifierPreparedCount} " +
                    $"preparation-concurrency={result.PreparationConcurrency} cli-version={result.CliVersion} " +
                    $"cache=retained output=none");
                return ExitCode.Success.Value;
            }
            catch (BuildException exception)
            {
                Console.Error.WriteLine(exception.Message);
                return ExitCode.InvalidInput.Value;
            }
            catch (AgentImageException exception)
            {
                Console.Error.WriteLine(exception.Message);
                return ExitCode.InternalFailure.Value;
            }
            catch (Exception exception) when (
                exception is RunConfigurationException or CopilotAdapterException or HarborTaskException)
            {
                Console.Error.WriteLine(exception.Message);
                return ExitCode.InvalidInput.Value;
            }
            catch (Exception exception) when (
                exception is VerifierExecutionException or IOException or OperationCanceledException)
            {
                Console.Error.WriteLine($"prebuild failed: {exception.Message}");
                return ExitCode.InternalFailure.Value;
            }
        });
        return command;
    }

    private static CliCommand CreateRunCommand(
        WharfConfiguration configuration,
        Option<string> logFormat,
        CancellationToken cancellationToken)
    {
        var command = new CliCommand("run", "Execute or preview a configured evaluation run.");
        var dryRun = new Option<bool>("--dry-run") { Description = "Validate and print a side-effect-free plan." };
        var noOp = new Option<bool>("--no-op")
        {
            Description = "Run a no-op container lifecycle instead of the AI agent; skip grading unless --oracle is also specified."
        };
        var oracle = new Option<bool>("--oracle")
        {
            Description = "Execute the task's solution/solve.sh and grade its patch in a pristine verifier workspace, without the AI agent."
        };
        dryRun.Aliases.Add("-d");
        var k = new Option<int?>("-k") { Description = "Attempts per task." };
        var n = new Option<int?>("-n") { Description = "Task concurrency." };
        var p = new Option<int?>("-p") { Description = "Agent and verifier preparation concurrency." };
        var batchSize = new Option<int?>("-b") { Description = "Maximum pending logical trials admitted by this invocation." };
        batchSize.Aliases.Add("--batch-size");
        var runDirectory = new Option<string?>("--run-directory")
        {
            Description = "Continue this exact retained run with -b; otherwise use the current run directory."
        };
        var outputFormat = new Option<string?>("--output-format") { Description = "Output format: text or json." };
        var outputDirectory = new Option<string?>("--output-directory") { Description = "Relative output directory." };
        var logFile = new Option<string?>("--log-file")
        {
            Description = "JSONL progress log path. Defaults to run.jsonl inside the run directory."
        };
        var model = CreateModelOption();
        var effort = CreateEffortOption();
        var cliVersion = CreateCliVersionOption();
        var cli = CreateCliOption();
        var retainWorkspaces = new Option<bool>("--retain-workspaces")
        {
            Description = "Retain terminal trial workspaces instead of deleting them after evidence capture."
        };
        var shortestFirst = new Option<bool>("--shortest-first")
        {
            Description = "Admit the shortest estimated tasks first within each K wave."
        };
        var include = new Option<string?>("--include")
        {
            Description = "Run only tasks matching the task ID, category, or language."
        };
        include.Aliases.Add("-i");
        var tasks = new Option<string>("--tasks")
        {
            Description = "Directory containing the dataset.toml or task.toml directories.",
            DefaultValueFactory = _ => Path.Combine(Directory.GetCurrentDirectory(), "tasks")
        };
        var verbose = new Option<bool>("--verbose") { Description = "Show run discovery and artifact details." };
        verbose.Aliases.Add("-v");
        command.Options.Add(dryRun);
        command.Options.Add(noOp);
        command.Options.Add(oracle);
        command.Options.Add(k);
        command.Options.Add(batchSize);
        command.Options.Add(runDirectory);
        command.Options.Add(n);
        command.Options.Add(p);
        command.Options.Add(outputFormat);
        command.Options.Add(outputDirectory);
        command.Options.Add(logFile);
        command.Options.Add(model);
        command.Options.Add(effort);
        command.Options.Add(cliVersion);
        command.Options.Add(cli);
        command.Options.Add(retainWorkspaces);
        command.Options.Add(shortestFirst);
        command.Options.Add(include);
        command.Options.Add(tasks);
        command.Options.Add(verbose);
        command.SetAction(parseResult =>
        {
            int? requestedBatch = parseResult.GetValue(batchSize);
            try
            {
                RunBatch.ValidateSize(requestedBatch);
                RunConfigurationResolver.RejectObsoleteEnvironment(RunConfigurationResolver.ReadEnvironment());
                string? directory = parseResult.GetValue(runDirectory);
                if (directory is not null && string.IsNullOrWhiteSpace(directory))
                    throw new RunException("--run-directory must name an existing run");
                if (directory is not null && requestedBatch is null)
                    throw new RunException("--run-directory on run requires -b or --batch-size");
                string currentDirectory = Directory.GetCurrentDirectory();
                if (requestedBatch is not null &&
                    (directory is not null ||
                     Path.Exists(Path.Combine(currentDirectory, RetainedRunMetadataStore.FileName)) ||
                     Path.Exists(Path.Combine(currentDirectory, RunBatch.FileName)) ||
                     (System.Text.RegularExpressions.Regex.IsMatch(
                         Path.GetFileName(currentDirectory), @"^all-\d+$") &&
                      File.Exists(Path.Combine(currentDirectory, "run.jsonl")))))
                {
                    Option[] immutableOptions =
                    [
                        noOp, oracle, k, n, p, outputFormat,
                        outputDirectory, model, effort, cliVersion, cli, retainWorkspaces,
                        shortestFirst, include, tasks, logFile
                    ];
                    foreach (Option option in immutableOptions)
                        if (parseResult.GetResult(option) is { Implicit: false })
                            throw new RunException(
                                $"batch continuation restores immutable run policy; remove {option.Name}");
                    RetainedResumePlan plan = BatchRunPlanning.Plan(
                        directory ?? currentDirectory, requestedBatch.Value);
                    BatchRunPlanning.Preview(
                        plan.Attempts.Select(item => item.Attempt).ToArray(),
                        requestedBatch.Value, plan.K *
                        RetainedRunMetadataStore.Read(plan.RunDirectory)!.Tasks.Count,
                        plan.CliVersion);
                    if (parseResult.GetValue(dryRun) || plan.Attempts.Count == 0)
                        return ExitCode.Success.Value;
                    RunConfiguration retained = plan.Configuration with
                    {
                        Credentials = new SecretSettings(
                            Environment.GetEnvironmentVariable("WHARF_API_KEY"),
                            Environment.GetEnvironmentVariable("WHARF_TOKEN"),
                            Environment.GetEnvironmentVariable("WHARF_PASSWORD"))
                    };
                    using WharfLogger batchLogger = WharfLogger.CreateDeferred(configuration with
                    {
                        Verbosity = Math.Max(configuration.Verbosity, parseResult.GetValue(verbose) ? 1 : 0)
                    });
                    RunResult continued = new RunService().Execute(
                        plan.TaskRoot, retained.OutputDirectory, retained, batchLogger,
                        cancellationToken: cancellationToken,
                        resume: new RunResumeTarget(plan.RunDirectory, plan.Attempts),
                        batchSize: requestedBatch);
                    Console.WriteLine($"batch status={continued.Status} run={plan.RunDirectory}");
                    return continued.Status == "quota-paused" ? ExitCode.QuotaPaused.Value : ExitCode.Success.Value;
                }
            }
            catch (Exception exception) when (exception is RunException or RecoveryException or
                RunConfigurationException or CopilotAdapterException or IOException)
            {
                Console.Error.WriteLine(exception.Message);
                return ExitCode.InvalidInput.Value;
            }
            if (!parseResult.GetValue(dryRun) || requestedBatch is not null)
            {
                try
                {
                    RunConfiguration runConfiguration = RunConfigurationResolver.Resolve(
                        UserConfigurationLoader.Load(),
                        new RunConfigurationOverrides(
                            K: parseResult.GetValue(k),
                            N: parseResult.GetValue(n),
                            P: parseResult.GetValue(p),
                            OutputFormat: parseResult.GetValue(outputFormat),
                            OutputDirectory: parseResult.GetValue(outputDirectory),
                            Model: parseResult.GetValue(model),
                            Effort: parseResult.GetValue(effort),
                            CliVersion: parseResult.GetValue(cliVersion),
                            Cli: parseResult.GetValue(cli),
                            RetainWorkspaces: parseResult.GetResult(retainWorkspaces) is { Implicit: false }
                                ? parseResult.GetValue(retainWorkspaces) : null,
                            ShortestFirst: parseResult.GetResult(shortestFirst) is { Implicit: false }
                                ? parseResult.GetValue(shortestFirst) : null,
                            NoOp: parseResult.GetValue(noOp) ? true : null,
                            Oracle: parseResult.GetValue(oracle) ? true : null),
                        RunConfigurationResolver.ReadEnvironment());
                    RunConfigurationValidator.Validate(runConfiguration);
                    string? taskRoot = parseResult.GetValue(tasks);
                    if (string.IsNullOrWhiteSpace(taskRoot))
                        throw new RunException("run task directory is required");
                    IReadOnlyList<HarborTask>? selectedTasks = null;
                    if (parseResult.GetValue(include) is { } includeExpression)
                    {
                        HarborTaskLoader loader = new();
                        selectedTasks = TaskSelector.Select(
                            loader.Load(taskRoot),
                            new TaskSelection(Include: includeExpression));
                        if (selectedTasks.Count == 0)
                        {
                            throw new RunException(
                                $"run task include did not match a task: {includeExpression}");
                        }
                    }
                    if (requestedBatch is not null && parseResult.GetValue(dryRun))
                    {
                        if (runConfiguration.NoOp || runConfiguration.Oracle)
                            throw new RunException("batch mode requires an AI agent run");
                        selectedTasks ??= new HarborTaskLoader().Load(taskRoot);
                        BatchRunPlanning.Preview(
                            TaskSelector.OrderAttemptsForAdmission(
                                TaskSelector.ExpandAttempts(selectedTasks, runConfiguration.K),
                                runConfiguration.ShortestFirst),
                            requestedBatch.Value, selectedTasks.Count * runConfiguration.K,
                            runConfiguration.CliVersion);
                        return ExitCode.Success.Value;
                    }
                    WharfConfiguration loggerConfiguration = configuration with
                    {
                        Verbosity = Math.Max(configuration.Verbosity, parseResult.GetValue(verbose) ? 1 : 0)
                    };
                    string? selectedLogFile = parseResult.GetValue(logFile);
                    using WharfLogger logger = selectedLogFile is null
                        ? WharfLogger.CreateDeferred(
                            loggerConfiguration,
                            Path.Combine(Directory.GetCurrentDirectory(), "run.jsonl"))
                        : WharfLogger.Create(loggerConfiguration, selectedLogFile);
                    RunResult result = new RunService(
                        imagePreparer: new DockerAgentImagePreparer(
                            progress: message => logger.Info(message), cli: runConfiguration.Cli)).Execute(
                        taskRoot,
                        runConfiguration.OutputDirectory,
                        runConfiguration,
                        logger,
                        selectedTasks,
                        cancellationToken: cancellationToken,
                        batchSize: requestedBatch);
                    if (requestedBatch is not null)
                        Console.WriteLine($"batch status={result.Status} " +
                            $"run={Path.Combine(result.JobDirectory, result.AttemptDirectory)} log={logger.JsonlPath}");
                    else
                        Console.WriteLine(
                            $"complete runs={(runConfiguration.NoOp || runConfiguration.Oracle ? result.TaskCount * runConfiguration.K : result.TaskCount)} " +
                            $"result={result.Status} " +
                            $"output={result.OutputDirectory} log={logger.JsonlPath}");
                    return result.Status == "quota-paused" ? ExitCode.QuotaPaused.Value : ExitCode.Success.Value;
                }
                catch (RunException exception)
                {
                    Console.Error.WriteLine(exception.Message);
                    return ExitCode.InvalidInput.Value;
                }
                catch (RunConfigurationException exception)
                {
                    Console.Error.WriteLine(exception.Message);
                    return ExitCode.InvalidInput.Value;
                }
                catch (CopilotAdapterException exception)
                {
                    Console.Error.WriteLine(exception.Message);
                    return ExitCode.InternalFailure.Value;
                }
                catch (IOException exception)
                {
                    Console.Error.WriteLine($"unable to create run artifacts: {exception.Message}");
                    return ExitCode.InternalFailure.Value;
                }
                catch (RecoveryException exception)
                {
                    Console.Error.WriteLine(exception.Message);
                    return ExitCode.InvalidInput.Value;
                }
            }

            try
            {
                string? rendered = DryRunService.Execute(
                    new RunConfigurationOverrides(
                        K: parseResult.GetValue(k),
                        N: parseResult.GetValue(n),
                        P: parseResult.GetValue(p),
                        OutputFormat: parseResult.GetValue(outputFormat),
                        OutputDirectory: parseResult.GetValue(outputDirectory),
                        Model: parseResult.GetValue(model),
                        Effort: parseResult.GetValue(effort),
                        CliVersion: parseResult.GetValue(cliVersion),
                        Cli: parseResult.GetValue(cli),
                        RetainWorkspaces: parseResult.GetResult(retainWorkspaces) is { Implicit: false }
                            ? parseResult.GetValue(retainWorkspaces) : null,
                        ShortestFirst: parseResult.GetResult(shortestFirst) is { Implicit: false }
                            ? parseResult.GetValue(shortestFirst) : null,
                        NoOp: parseResult.GetValue(noOp) ? true : null,
                        Oracle: parseResult.GetValue(oracle) ? true : null),
                    parseResult.GetValue(outputFormat));
                Console.WriteLine(rendered);
                return ExitCode.Success.Value;
            }
            catch (RunConfigurationException exception)
            {
                Console.Error.WriteLine(exception.Message);
                return ExitCode.InvalidInput.Value;
            }
        });
        return command;
    }

    private static CliCommand CreateResumeCommand(
        WharfConfiguration configuration,
        CancellationToken cancellationToken)
    {
        var command = new CliCommand(
            "resume",
            "Resume unfinished logical attempts in an existing run directory.");
        var runDirectory = new Option<string>("--run-directory")
        {
            Description = "Existing Wharf all-N run directory."
        };
        var tasks = new Option<string?>("--tasks")
        {
            Description = "Task root. Inferred from retained results when omitted."
        };
        var n = new Option<int?>("-n") { Description = "Override retained task concurrency." };
        var p = new Option<int?>("-p") { Description = "Override retained preparation concurrency." };
        var dryRun = new Option<bool>("--dry-run")
        {
            Description = "Validate and list the resume plan without running trials."
        };
        dryRun.Aliases.Add("-d");
        var verbose = new Option<bool>("--verbose")
        {
            Description = "Show resume execution details."
        };
        verbose.Aliases.Add("-v");
        command.Options.Add(runDirectory);
        command.Options.Add(tasks);
        command.Options.Add(n);
        command.Options.Add(p);
        command.Options.Add(dryRun);
        command.Options.Add(verbose);
        command.SetAction(parseResult =>
        {
            try
            {
                string? requestedRun = parseResult.GetValue(runDirectory);
                if (string.IsNullOrWhiteSpace(requestedRun))
                    throw new RecoveryException("resume run directory is required");

                RunConfigurationResolver.RejectObsoleteEnvironment(
                    new Dictionary<string, string?>
                    {
                        ["WHARF_CLI_VERSION"] = Environment.GetEnvironmentVariable("WHARF_CLI_VERSION"),
                        ["CLI_VERSION"] = Environment.GetEnvironmentVariable("CLI_VERSION"),
                        ["WHARF_CONTAINER_CPUS"] = Environment.GetEnvironmentVariable("WHARF_CONTAINER_CPUS")
                    });
                RetainedResumePlan plan = new RetainedRunResumePlanner().Plan(
                    requestedRun,
                    parseResult.GetValue(tasks),
                    parseResult.GetValue(n),
                    parseResult.GetValue(p));
                Console.WriteLine(
                    $"resume completed={plan.CompletedCount} pending={plan.Attempts.Count} " +
                    $"K={plan.K} N={plan.N} P={plan.P} model={plan.Model} " +
                    $"effort={plan.Effort} cli={plan.CliVersion}");
                if (parseResult.GetValue(dryRun) || plan.Attempts.Count == 0)
                {
                    foreach (RetainedResumeAttempt attempt in plan.Attempts)
                    {
                        Console.WriteLine(
                            $"pending task={attempt.Attempt.Task.TaskId} " +
                            $"attempt={attempt.Attempt.AttemptNumber} " +
                            $"trial-retry={attempt.TrialRetry}");
                    }
                    return ExitCode.Success.Value;
                }

                RunConfiguration runConfiguration = plan.Configuration with
                {
                    N = plan.N,
                    P = Math.Min(plan.P, plan.N),
                    Credentials = new SecretSettings(
                        Environment.GetEnvironmentVariable("WHARF_API_KEY"),
                        Environment.GetEnvironmentVariable("WHARF_TOKEN"),
                        Environment.GetEnvironmentVariable("WHARF_PASSWORD"))
                };
                RunConfigurationValidator.Validate(runConfiguration);
                WharfConfiguration loggerConfiguration = configuration with
                {
                    Verbosity = Math.Max(
                        configuration.Verbosity,
                        parseResult.GetValue(verbose) ? 1 : 0)
                };
                using WharfLogger logger = WharfLogger.CreateDeferred(
                    loggerConfiguration,
                    Path.Combine(Directory.GetCurrentDirectory(), "run.jsonl"));
                IReadOnlyList<HarborTask> loadedTasks =
                    new HarborTaskLoader().Load(plan.TaskRoot);
                RunResult result = new RunService(
                    imagePreparer: new DockerAgentImagePreparer(
                        progress: message => logger.Info(message), cli: runConfiguration.Cli)).Execute(
                    plan.TaskRoot,
                    "jobs",
                    runConfiguration,
                    logger,
                    loadedTasks,
                    cancellationToken: cancellationToken,
                    resume: new RunResumeTarget(plan.RunDirectory, plan.Attempts));
                Console.WriteLine(
                    $"resume {(result.Status == "quota-paused" ? "quota-paused" : "complete")} " +
                    $"trials={plan.Attempts.Count} " +
                    $"run={result.AttemptDirectory} log={logger.JsonlPath}");
                return result.Status == "quota-paused" ? ExitCode.QuotaPaused.Value : ExitCode.Success.Value;
            }
            catch (Exception exception) when (
                exception is RecoveryException or
                RunException or
                RunConfigurationException or
                CopilotAdapterException or
                IOException)
            {
                Console.Error.WriteLine(exception.Message);
                return ExitCode.InvalidInput.Value;
            }
        });
        return command;
    }

    private static CliCommand CreateProgressCommand()
    {
        var command = new CliCommand(
            "progress",
            "Summarize an executing or completed run from its JSONL log.");
        var logFile = new Option<string>("--log-file")
        {
            Description = "JSONL progress log path.",
            DefaultValueFactory = _ => "run.jsonl"
        };
        var json = new Option<bool>("--json") { Description = "Render the summary as JSON." };
        var verbose = new Option<bool>("--verbose")
        {
            Description = "List active trials by descending stage duration."
        };
        verbose.Aliases.Add("-v");
        command.Options.Add(logFile);
        command.Options.Add(json);
        command.Options.Add(verbose);
        command.SetAction(parseResult =>
        {
            try
            {
                string? path = parseResult.GetValue(logFile);
                if (string.IsNullOrWhiteSpace(path))
                {
                    Console.Error.WriteLine("progress log file is required");
                    return ExitCode.InvalidInput.Value;
                }

                RunProgress progress = ProgressService.Read(path);
                if (parseResult.GetValue(json))
                {
                    Console.WriteLine(JsonSerializer.Serialize(progress, new JsonSerializerOptions
                    {
                        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
                    }));
                }
                else
                {
                    foreach (string line in FormatProgress(
                                 progress,
                                 parseResult.GetValue(verbose)))
                        Console.WriteLine(line);
                }

                return ExitCode.Success.Value;
            }
            catch (FileNotFoundException exception)
            {
                Console.Error.WriteLine(exception.Message);
                return ExitCode.InvalidInput.Value;
            }
        });
        return command;
    }

    internal static IReadOnlyList<string> FormatProgress(
        RunProgress progress,
        bool verbose = false)
    {
        var lines = new List<string>
        {
            (
                        $"completed={progress.TestsCompleted} pass-rate={FormatPercent(progress.PassPercent)} " +
                        $"pass@={progress.PassAtTotal} failed={progress.FailedTests} " +
                        $"errors={progress.Errors} timeouts={progress.Timeouts} " +
                        $"retries={progress.Retries} missing-grader={progress.MissingGraderResults}"),
            (
                        $"queued={progress.Queued} running={progress.TestsRunning} building={progress.Building} " +
                        $"agent={progress.Agents} verifier={progress.Verifiers} cleanup={progress.Cleanup}"),
            (
                        $"avg-cost={FormatCost(progress.AverageCost)} " +
                        $"total-cost={FormatCost(progress.TotalCost)}")
        };
        if (progress.ByK.Keys.Any(k => k > 1))
        {
            foreach ((int k, ProgressGroup group) in progress.ByK.OrderBy(item => item.Key))
            {
                lines.Add(
                            $"k={k} completed={group.TestsCompleted} " +
                            $"pass-rate={FormatPercent(group.PassPercent)} " +
                            $"pass@={group.PassAtTotal} failed={group.FailedTests} " +
                            $"errors={group.Errors} timeouts={group.Timeouts}");
                lines.Add(
                            $"k={k} avg-cost={FormatCost(group.AverageCost)} " +
                            $"total-cost={FormatCost(group.TotalCost)}");
            }
        }

        foreach ((string type, int count) in progress.ErrorTypes.OrderBy(item => item.Key))
            lines.Add($"error-type={type} count={count}");
        foreach ((string type, int count) in
                 (progress.MissingGraderTypes ?? new Dictionary<string, int>())
                 .OrderBy(item => item.Key))
        {
            lines.Add($"missing-grader-type={type} count={count}");
        }
        foreach (PreparationWaitAggregate wait in
                 (progress.PreparationWaits ?? [])
                 .OrderBy(item => item.K)
                 .ThenBy(item => item.Operation, StringComparer.Ordinal))
        {
            lines.Add(
                $"queue-wait operation={wait.Operation} k={wait.K} count={wait.Count} " +
                $"avg={wait.AverageWaitMilliseconds:0.##}ms " +
                $"max={wait.MaximumWaitMilliseconds}ms total={wait.TotalWaitMilliseconds}ms");
        }
        if (verbose && progress.ActiveTrials.Count > 0)
        {
            lines.Add(string.Empty);
            int stageWidth = progress.ActiveTrials.Count == 0
                ? 0
                : progress.ActiveTrials.Max(trial => trial.Stage.Length);
            foreach (ActiveTrialProgress trial in progress.ActiveTrials)
            {
                lines.Add(
                    $"{WharfLogger.FormatElapsed(
                        TimeSpan.FromMilliseconds(trial.DurationMilliseconds))} " +
                    $"{trial.Stage.PadRight(stageWidth)} {trial.Name}");
            }
        }

        return lines;
    }

    private static string FormatCost(decimal? cost) =>
        cost?.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) ?? "unknown";

    private static string FormatPercent(decimal? value) =>
        value.HasValue
            ? value.Value.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) + "%"
            : "unknown";

    private static CliCommand CreateVersionCommand()
    {
        var command = new CliCommand("version", "Print the Wharf version.");
        command.SetAction(_ =>
        {
            Console.WriteLine(WharfVersion.Current);
            return ExitCode.Success.Value;
        });
        return command;
    }

    private static CliCommand CreateAnalyticsCommand()
    {
        var command = new CliCommand(
            "analytics",
            "Export portable trial analytics or rebuild a data-only manifest.");
        command.Subcommands.Add(CreateAnalyticsExportCommand());
        command.Subcommands.Add(CreateAnalyticsManifestCommand());
        return command;
    }

    private static CliCommand CreateAnalyticsExportCommand()
    {
        var command = new CliCommand(
            "export",
            "Discover completed all-N runs and export combined JSONL per arm.");
        var runDirectory = new Option<string>("--run-directory")
        {
            Description = "Jobs tree, arm directory, or individual all-N run.",
            DefaultValueFactory = _ => "jobs"
        };
        var output = new Option<string>("--output")
        {
            Description = "Explicit JSONL output path for a single arm."
        };
        var outputDirectory = new Option<string?>("--output-directory")
        {
            Description = "Export directory. Defaults to data beside the jobs directory."
        };
        var recompute = new Option<bool>("--recompute")
        {
            Description = "Rebuild and replace existing arm JSONL exports."
        };
        var arm = new Option<string>("--arm") { Description = "Canonical benchmark arm name." };
        var agent = new Option<string>("--agent")
        {
            Description = "Agent product name; inferred from retained evidence."
        };
        var agentVersion = new Option<string?>("--agent-version")
        {
            Description = "Effective agent version."
        };
        var model = new Option<string>("--model") { Description = "Effective model name." };
        model.Aliases.Add("-m");
        var effort = new Option<string>("--effort")
        {
            Description = "Effective reasoning effort; inferred from retained evidence."
        };
        effort.Aliases.Add("-e");
        var subagents = new Option<bool?>("--subagents")
        {
            Description = "Explicit subagent availability; unknown when omitted."
        };
        var job = new Option<string?>("--job") { Description = "Retained job directory name; inferred when omitted." };
        command.Options.Add(runDirectory);
        command.Options.Add(output);
        command.Options.Add(outputDirectory);
        command.Options.Add(recompute);
        command.Options.Add(arm);
        command.Options.Add(agent);
        command.Options.Add(agentVersion);
        command.Options.Add(model);
        command.Options.Add(effort);
        command.Options.Add(subagents);
        command.Options.Add(job);
        command.SetAction(parseResult =>
        {
            try
            {
                int trials = new AnalyticsExportDiscovery().Export(
                    new AnalyticsDiscoveryOptions(
                        RequiredOption(parseResult.GetValue(runDirectory), "run directory"),
                        parseResult.GetValue(outputDirectory),
                        parseResult.GetValue(recompute),
                        parseResult.GetValue(output),
                        parseResult.GetValue(arm),
                        parseResult.GetValue(agent),
                        parseResult.GetValue(agentVersion),
                        parseResult.GetValue(model),
                        parseResult.GetValue(effort),
                        parseResult.GetValue(subagents),
                        parseResult.GetValue(job)),
                    Console.WriteLine);
                Console.WriteLine($"analytics exported-trials={trials}");
                return ExitCode.Success.Value;
            }
            catch (Exception exception) when (
                exception is AnalyticsEvidenceException or RecoveryException or
                    RunException or RunConfigurationException)
            {
                Console.Error.WriteLine(exception.Message);
                return ExitCode.InvalidInput.Value;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                Console.Error.WriteLine($"unable to export analytics: {exception.Message}");
                return ExitCode.InternalFailure.Value;
            }
        });
        return command;
    }

    private static CliCommand CreateAnalyticsManifestCommand()
    {
        var command = new CliCommand(
            "manifest",
            "Rebuild manifest.json strictly from analytics JSONL files.");
        var dataDirectory = new Option<string>("--data-directory")
        {
            Description = "Directory containing canonical analytics JSONL files.",
            DefaultValueFactory = _ => Path.Combine(Directory.GetCurrentDirectory(), "data")
        };
        var output = new Option<string?>("--output")
        {
            Description = "Manifest output path. Defaults to <data-directory>/manifest.json."
        };
        command.Options.Add(dataDirectory);
        command.Options.Add(output);
        command.SetAction(parseResult =>
        {
            try
            {
                string directory = RequiredOption(
                    parseResult.GetValue(dataDirectory),
                    "analytics data directory");
                IReadOnlyList<DataManifestEntry> entries =
                    new DataManifestBuilder().Build(directory, parseResult.GetValue(output));
                Console.WriteLine(
                    $"manifest arms={entries.Count} trials={entries.Sum(entry => entry.Trials)} " +
                    $"data={Path.GetFullPath(directory)}");
                return ExitCode.Success.Value;
            }
            catch (AnalyticsEvidenceException exception)
            {
                Console.Error.WriteLine(exception.Message);
                return ExitCode.InvalidInput.Value;
            }
            catch (IOException exception)
            {
                Console.Error.WriteLine($"unable to build analytics manifest: {exception.Message}");
                return ExitCode.InternalFailure.Value;
            }
        });
        return command;
    }

    private static string RequiredOption(string? value, string name) =>
        !string.IsNullOrWhiteSpace(value)
            ? value
            : throw new AnalyticsEvidenceException($"{name} is required");

    private static CliCommand CreateSmokeCommand(
        Func<WharfConfiguration> getConfiguration, CancellationToken cancellationToken)
    {
        var command = new CliCommand("smoke", "Run one task through the run pipeline.");
        var kubeContext = new Option<string?>("--kube-context")
        {
            Description = "Only list Kubernetes nodes using the named context; does not run a smoke task."
        };
        var taskRoot = new Option<string>("--tasks")
        {
            Description = "Directory containing smoke task.toml directories.",
            DefaultValueFactory = _ => Path.Combine(Directory.GetCurrentDirectory(), "smoke-tasks")
        };
        var outputDirectory = new Option<string>("--output-directory")
        {
            Description = "Directory for smoke artifacts and reports.",
            DefaultValueFactory = _ => Path.Combine(
                Directory.GetCurrentDirectory(),
                "jobs")
        };
        var allowUnsupported = new Option<bool>("--allow-unsupported-host")
        {
            Description = "Override platform classification only; Docker and capacity failures still block."
        };
        var json = new Option<bool>("--json") { Description = "Render the smoke result as JSON." };
        var verbose = new Option<bool>("--verbose") { Description = "Show smoke and run selection details." };
        verbose.Aliases.Add("-v");
        var veryVerbose = new Option<bool>("-vv") { Description = "Show task metadata and checksums." };
        var diagnostic = new Option<bool>("-vvv") { Description = "Show diagnostic task paths and resources." };
        var include = new Option<string?>("--include")
        {
            Description = "Select a smoke task by ID or dataset name."
        };
        var cli = CreateCliOption();
        include.Aliases.Add("-i");
        var model = CreateModelOption();
        var effort = CreateEffortOption();
        var cliVersion = CreateCliVersionOption();
        command.Options.Add(taskRoot);
        command.Options.Add(outputDirectory);
        command.Options.Add(allowUnsupported);
        command.Options.Add(json);
        command.Options.Add(verbose);
        command.Options.Add(veryVerbose);
        command.Options.Add(diagnostic);
        command.Options.Add(include);
        command.Options.Add(cli);
        command.Options.Add(model);
        command.Options.Add(effort);
        command.Options.Add(cliVersion);
        command.Options.Add(kubeContext);
        command.SetAction(async parseResult =>
        {
            try
            {
                if (parseResult.GetResult(kubeContext) is { Implicit: false })
                {
                    string? context = parseResult.GetValue(kubeContext);
                    if (string.IsNullOrWhiteSpace(context))
                        throw new SmokeException("--kube-context must name a Kubernetes context");
                    Option[] smokeOptions =
                    [
                        taskRoot, outputDirectory, allowUnsupported, json, verbose,
                        veryVerbose, diagnostic, include, cli, model, effort, cliVersion
                    ];
                    foreach (Option option in smokeOptions)
                        if (parseResult.GetResult(option) is { Implicit: false })
                            throw new SmokeException(
                                $"{option.Name} cannot be combined with --kube-context while it only lists nodes");
                    return await ListKubernetesNodesAsync(context, cancellationToken);
                }

                string? selectedTaskRoot = parseResult.GetValue(taskRoot);
                if (selectedTaskRoot is null)
                    throw new SmokeException("smoke task directory is required");
                RunConfigurationResolver.RejectObsoleteEnvironment(
                    new Dictionary<string, string?>
                    {
                        ["WHARF_CLI_VERSION"] = Environment.GetEnvironmentVariable("WHARF_CLI_VERSION"),
                        ["CLI_VERSION"] = Environment.GetEnvironmentVariable("CLI_VERSION"),
                        ["WHARF_CONTAINER_CPUS"] = Environment.GetEnvironmentVariable("WHARF_CONTAINER_CPUS")
                    });
                UserConfiguration defaults = UserConfigurationLoader.Load();
                var docker = new DockerProbe();
                HostCheckReport host = new HostCheckService(
                    [new PlatformProbe(), docker, new CapacityProbe(docker)])
                    .Check(new HostCheckOptions(parseResult.GetValue(allowUnsupported)));
                string? output = parseResult.GetValue(outputDirectory);
                if (output is null)
                    throw new SmokeException("smoke output directory is required");
                int localVerbosity = parseResult.GetValue(diagnostic) ? 3 :
                    parseResult.GetValue(veryVerbose) ? 2 :
                    parseResult.GetValue(verbose) ? 1 : 0;
                WharfConfiguration loggerConfiguration = getConfiguration() with
                {
                    Verbosity = Math.Max(getConfiguration().Verbosity, localVerbosity)
                };
                using WharfLogger logger = WharfLogger.Create(loggerConfiguration);
                SmokeResult result = new SmokeService().Run(
                    selectedTaskRoot,
                    output,
                    host,
                    logger,
                    parseResult.GetValue(include),
                    parseResult.GetValue(cli),
                    parseResult.GetValue(model),
                    parseResult.GetValue(effort),
                    parseResult.GetValue(cliVersion),
                    defaults);
                if (parseResult.GetValue(json))
                    Console.WriteLine(JsonSerializer.Serialize(result, new JsonSerializerOptions
                    {
                        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
                    }));
                else
                    Console.WriteLine(
                        $"complete task={result.TaskId} result={result.Status} output={result.OutputDirectory}");
                return result.ExitCode;
            }
            catch (Exception exception) when (
                exception is SmokeException or RunConfigurationException)
            {
                Console.Error.WriteLine(exception.Message);
                return ExitCode.InvalidInput.Value;
            }
            catch (CopilotAdapterException exception)
            {
                Console.Error.WriteLine(exception.Message);
                return ExitCode.InternalFailure.Value;
            }
            catch (IOException exception)
            {
                Console.Error.WriteLine($"unable to create smoke artifacts: {exception.Message}");
                return ExitCode.InternalFailure.Value;
            }
        });
        return command;
    }

    private static async Task<int> ListKubernetesNodesAsync(string context, CancellationToken cancellationToken)
    {
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var startInfo = new ProcessStartInfo("kubectl")
            {
                UseShellExecute = false,
                ArgumentList = { $"--context={context}", "get", "nodes" }
            };
            using Process process = Process.Start(startInfo)
                ?? throw new InvalidOperationException("kubectl process could not be started");
            try
            {
                await process.WaitForExitAsync(cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                try
                {
                    process.Kill(entireProcessTree: true);
                }
                catch (InvalidOperationException) when (process.HasExited)
                {
                }
                await process.WaitForExitAsync(CancellationToken.None);
                throw;
            }
            return process.ExitCode;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            Console.Error.WriteLine("Kubernetes node probe cancelled");
            return 130;
        }
        catch (Exception exception) when (exception is Win32Exception or InvalidOperationException)
        {
            Console.Error.WriteLine($"unable to run kubectl: {exception.Message}");
            return ExitCode.InternalFailure.Value;
        }
    }

    private static Option<string?> CreateCliOption() => new("--cli")
    {
        Description = "Agent CLI: copilot (default), claude, or codex."
    };

    private static Option<string?> CreateCliVersionOption() => new("--cli-version")
    {
        Description = "Exact selected CLI version, or latest."
    };

    private static Option<string?> CreateModelOption()
    {
        var option = new Option<string?>("--model") { Description = "Model name." };
        option.Aliases.Add("-m");
        return option;
    }

    private static Option<string?> CreateEffortOption()
    {
        var option = new Option<string?>("--effort")
        {
            Description = "Model effort: default, low, medium, high, or max."
        };
        option.Aliases.Add("-e");
        return option;
    }

    private static CliCommand CreateCompletionsCommand()
    {
        var shell = new Argument<string>("shell");
        shell.CompletionSources.Add("zsh");
        var command = new CliCommand("completions", "Print a sourceable Zsh completion script.");
        command.Aliases.Add("completion");
        command.Arguments.Add(shell);
        command.SetAction(parseResult =>
        {
            string? value = parseResult.GetValue(shell);
            if (value != "zsh")
            {
                Console.Error.WriteLine("completions currently supports only zsh");
                return ExitCode.InvalidInput.Value;
            }

            Console.WriteLine("""
                #compdef wharf

                _wharf() {
                    local line="${BUFFER[1,CURSOR]}"
                    local character output
                    local -i position=0
                    local -a suggestions

                    # System.CommandLine cursor positions use UTF-16 code units.
                    for character in "${(@s::)line}"; do
                        (( position += 1 + (#character > 65535) ))
                    done
                    output=$(command wharf "[suggest:$position]" "$line") || return $?
                    if [[ -n "$output" ]]; then
                        suggestions=("${(@f)output}")
                        _describe 'wharf' suggestions
                    else
                        _files
                    fi
                }

                compdef _wharf wharf
                """);
            return ExitCode.Success.Value;
        });
        return command;
    }
}
