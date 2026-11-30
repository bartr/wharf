namespace Wharf.Kubernetes;

internal sealed class KubernetesIdentityWatch : IAsyncDisposable
{
    private readonly CancellationTokenSource lifetime = new();
    private readonly List<Task> tasks = [];
    private bool disposing;
    public CancellationToken Token => lifetime.Token;

    public static async Task<KubernetesIdentityWatch> StartAsync(KubectlTransport transport,
        KubernetesSmokeBackend backend, string ns, KubernetesResource namespaceResource,
        KubernetesResource pod, CancellationToken cancellationToken, TimeSpan timeout)
    {
        var watch = new KubernetesIdentityWatch();
        try
        {
            foreach (KubernetesResource expected in new[] { namespaceResource, pod })
            {
                var initial = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                string resource = expected.Kind.ToLowerInvariant() + "/" + expected.Name;
                Task task = ObserveAsync();
                watch.tasks.Add(task);
                using var handshake = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, watch.Token);
                handshake.CancelAfter(TimeSpan.FromSeconds(15));
                await initial.Task.WaitAsync(handshake.Token);

                async Task ObserveAsync()
                {
                    try
                    {
                        await transport.WatchAsync(ns, resource, frame =>
                        {
                            backend.Record("identity-watch", new { resource, frame });
                            if (frame.Uid != expected.Uid || frame.Name != expected.Name || frame.Type != "ADDED" ||
                                initial.Task.IsCompleted)
                                watch.lifetime.Cancel();
                            else
                                initial.TrySetResult();
                        }, watch.Token, timeout);
                    }
                    catch (Exception exception) when (exception is KubernetesException or OperationCanceledException or IOException)
                    {
                        if (!watch.disposing)
                        {
                            backend.Record("identity-watch-error", new { resource, reason = exception.Message });
                            watch.lifetime.Cancel();
                        }
                    }
                }
            }
            return watch;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            await watch.DisposeAsync();
            throw;
        }
        catch
        {
            await watch.DisposeAsync();
            throw new KubernetesException("owned resource watch could not be established");
        }
    }

    public void RequireValid()
    {
        if (Token.IsCancellationRequested)
            throw new KubernetesException("owned namespace/pod watch was lost or changed");
    }

    public async ValueTask DisposeAsync()
    {
        disposing = true;
        lifetime.Cancel();
        await Task.WhenAll(tasks);
    }
}
