using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;

namespace Swms.Integration.Nats;

/// <summary>Healthy when the integration is off or connected; degraded (not unhealthy) while NATS is unreachable,
/// because the application keeps working and the outbox catches up later.</summary>
public sealed class IntegrationHealthCheck(NatsBus bus, IOptions<IntegrationOptions> options) : IHealthCheck
{
    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        if (!options.Value.Enabled)
            return Task.FromResult(HealthCheckResult.Healthy("integration disabled"));
        return Task.FromResult(bus.IsConnected
            ? HealthCheckResult.Healthy("connected")
            : HealthCheckResult.Degraded("not connected to NATS"));
    }
}
