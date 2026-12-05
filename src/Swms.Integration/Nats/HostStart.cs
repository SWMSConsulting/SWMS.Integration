using Microsoft.Extensions.Hosting;

namespace Swms.Integration.Nats;

/// <summary>
/// Waits until the host has started. Background services run their first lines before the web host has built its
/// pipeline; XAF registers the business classes only then. An XPO object space created earlier fails ("class is not
/// registered") or freezes an incomplete data model, and XAF crashes when it registers the rest ("Cannot modify
/// Dictionary because ThreadSafeDataLayer uses it").
/// </summary>
internal static class HostStart
{
    public static Task WaitAsync(IHostApplicationLifetime lifetime, CancellationToken cancellationToken)
    {
        if (lifetime.ApplicationStarted.IsCancellationRequested)
            return Task.CompletedTask;
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        lifetime.ApplicationStarted.Register(() => started.TrySetResult());
        cancellationToken.Register(() => started.TrySetCanceled(cancellationToken));
        return started.Task;
    }
}
