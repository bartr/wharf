using Wharf.Configuration;
using Wharf.Tasks;
using Wharf.Verifier;

namespace Wharf.Run;

public sealed record VerifierPreparationRequest(
    HarborTask Task,
    string AgentWorkspaceDirectory,
    string TrialDirectory,
    string EvidenceDirectory,
    string ArtifactsDirectory,
    string Patch,
    TimeSpan Timeout,
    int Retry);

public sealed record VerifierPreparation(
    PristineVerifierService Service,
    PreparedVerifierRun Prepared,
    IAsyncDisposable Lease);

public interface IVerifierAcceptanceLease : IAsyncDisposable
{
    Task AcceptAsync(CancellationToken cancellationToken);
}

public interface IVerifierPreparation
{
    string Backend { get; }
    string Context { get; }
    void InitializeRun(string runDirectory, RunConfiguration configuration, IReadOnlyList<HarborTask> tasks);
    Task<VerifierPreparation> PrepareAsync(VerifierPreparationRequest request, CancellationToken cancellationToken);
}
