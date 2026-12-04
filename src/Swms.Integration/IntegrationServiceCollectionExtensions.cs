using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Swms.Integration.Messaging;
using Swms.Integration.Nats;

namespace Swms.Integration;

public static class IntegrationServiceCollectionExtensions
{
    /// <summary>
    /// Options, message builder, NATS connection, outbox publisher and inbox consumer. The application registers its
    /// <see cref="IOutboxStore"/> and <see cref="IInboxHandler"/> (scoped) and its consumers
    /// (<see cref="AddIntegrationConsumer"/>). <paramref name="runServices"/>: false in hosts that only write the
    /// outbox (e.g. a Web API next to the main app).
    /// </summary>
    public static IServiceCollection AddSwmsIntegration(this IServiceCollection services, IConfiguration configuration,
        bool runServices = true)
    {
        services.AddOptions<IntegrationOptions>()
            .Bind(configuration.GetSection(IntegrationOptions.SectionName))
            .Validate(o => { o.Validate(); return true; });
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton(sp => sp.GetRequiredService<IOptions<IntegrationOptions>>().Value);
        services.TryAddSingleton(sp => new IntegrationMessages(sp.GetRequiredService<IOptions<IntegrationOptions>>().Value,
            sp.GetRequiredService<TimeProvider>()));
        if (!runServices)
            return services;

        services.TryAddSingleton<NatsBus>();
        services.TryAddSingleton<IBusTransport, NatsTransport>();
        services.TryAddSingleton<IStateStore, NatsStateStore>();
        services.TryAddSingleton<OutboxPublisher>();
        services.TryAddSingleton<InboxProcessor>();
        services.AddHostedService<OutboxPublisherService>();
        services.AddHostedService<InboxConsumerService>();
        services.AddHealthChecks().AddCheck<IntegrationHealthCheck>("integration");
        return services;
    }

    public static IServiceCollection AddIntegrationConsumer(this IServiceCollection services, ConsumerDefinition consumer)
    {
        services.AddSingleton(consumer);
        return services;
    }
}
