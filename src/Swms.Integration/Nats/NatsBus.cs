using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NATS.Client.Core;
using NATS.Client.JetStream;
using NATS.Client.JetStream.Models;
using NATS.Client.KeyValueStore;
using Swms.Integration.Contracts;

namespace Swms.Integration.Nats;

/// <summary>The shared NATS connection of this process, with JetStream and the state bucket; creates the topology once.</summary>
public sealed class NatsBus(IOptions<IntegrationOptions> options, ILoggerFactory loggerFactory) : IAsyncDisposable
{
    private readonly IntegrationOptions opts = options.Value;
    private readonly ILogger logger = loggerFactory.CreateLogger<NatsBus>();
    private readonly SemaphoreSlim gate = new(1, 1);
    private NatsConnection? connection;
    private INatsJSContext? jetStream;
    private INatsKVStore? state;

    public bool IsConnected => connection?.ConnectionState == NatsConnectionState.Open;

    public async Task<INatsJSContext> JetStreamAsync(CancellationToken cancellationToken)
    {
        await EnsureAsync(cancellationToken);
        return jetStream!;
    }

    public async Task<INatsKVStore> StateAsync(CancellationToken cancellationToken)
    {
        await EnsureAsync(cancellationToken);
        return state!;
    }

    public async Task<NatsConnection> ConnectionAsync(CancellationToken cancellationToken)
    {
        await EnsureAsync(cancellationToken);
        return connection!;
    }

    private async Task EnsureAsync(CancellationToken cancellationToken)
    {
        if (state is not null)
            return;
        await gate.WaitAsync(cancellationToken);
        try
        {
            if (state is not null)
                return;
            connection ??= new NatsConnection(new NatsOpts
            {
                Url = opts.Url,
                Name = $"swms-{opts.System}",
                LoggerFactory = loggerFactory,
                AuthOpts = new NatsAuthOpts
                {
                    Username = string.IsNullOrEmpty(opts.Username) ? null : opts.Username,
                    Password = string.IsNullOrEmpty(opts.Password) ? null : opts.Password,
                    CredsFile = string.IsNullOrEmpty(opts.CredsFile) ? null : opts.CredsFile,
                },
                RetryOnInitialConnect = true,
                MaxReconnectRetry = -1,
            });
            await connection.ConnectAsync();
            var js = new NatsJSContext(connection);
            INatsKVStore kv;
            if (opts.EnsureTopology)
                kv = await EnsureTopologyAsync(js, cancellationToken);
            else
                kv = await new NatsKVContext(js).GetStoreAsync(Subjects.StateBucket, cancellationToken);
            jetStream = js;
            state = kv;
            logger.LogInformation("Integration bus connected to {Url} as {System}", opts.Url, opts.System);
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task<INatsKVStore> EnsureTopologyAsync(INatsJSContext js, CancellationToken cancellationToken)
    {
        await js.CreateOrUpdateStreamAsync(new StreamConfig(Subjects.EventsStream, [$"{Subjects.EventsPrefix}.>"])
        {
            Description = "Business events of all SWMS modules (unified namespace)",
            Storage = StreamConfigStorage.File,
            Retention = StreamConfigRetention.Limits,
            MaxAge = opts.EventsMaxAge,
            DuplicateWindow = opts.DuplicateWindow,
            NumReplicas = opts.Replicas,
        }, cancellationToken);
        await js.CreateOrUpdateStreamAsync(new StreamConfig(Subjects.SnapshotStream, [$"{Subjects.SnapshotPrefix}.>"])
        {
            Description = "Full object states for the initial reconciliation",
            Storage = StreamConfigStorage.File,
            MaxAge = opts.SnapshotMaxAge,
            MaxMsgsPerSubject = 1,
            DuplicateWindow = opts.DuplicateWindow,
            NumReplicas = opts.Replicas,
        }, cancellationToken);
        await js.CreateOrUpdateStreamAsync(new StreamConfig(Subjects.DeadLetterStream, [$"{Subjects.DeadLetterPrefix}.>"])
        {
            Description = "Messages a consumer could not process",
            Storage = StreamConfigStorage.File,
            MaxAge = opts.DeadLetterMaxAge,
            NumReplicas = opts.Replicas,
        }, cancellationToken);
        return await new NatsKVContext(js).CreateOrUpdateStoreAsync(new NatsKVConfig(Subjects.StateBucket)
        {
            Description = "Current state of all business objects (unified namespace)",
            History = opts.StateHistory,
            Storage = NatsKVStorageType.File,
            NumberOfReplicas = opts.Replicas,
        }, cancellationToken);
    }

    public async ValueTask DisposeAsync()
    {
        if (connection is not null)
            await connection.DisposeAsync();
        gate.Dispose();
    }
}
