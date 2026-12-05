using Swms.Integration.Contracts;
using Swms.Integration.Sync;

namespace Swms.Integration.Messaging;

/// <summary>Builds outbox messages with subject and CloudEvents headers.</summary>
public sealed class IntegrationMessages(IntegrationOptions options, TimeProvider? clock = null)
{
    private readonly TimeProvider time = clock ?? TimeProvider.System;

    public string System => options.System;

    /// <summary>The integration settings (e.g. whether local changes are captured).</summary>
    public IntegrationOptions Options => options;

    public DateTimeOffset Now => time.GetUtcNow();

    /// <summary>A master data change (created, changed, deleted, …) or a snapshot. Both are merged into the state
    /// bucket: a snapshot seeds the current state, so a later patch of an object a receiver does not know yet can be
    /// completed from there.</summary>
    public OutboxMessageData Change(EntityChangeV1 change, string? correlationId = null)
    {
        var type = change.Type;
        var subject = change.Kind == EventNames.Snapshot
            ? Subjects.Snapshot(type, change.Id, change.Source, options.Enterprise)
            : Subjects.Event(type, change.Id, change.Kind, options.Enterprise);
        return Build(type, change.Id, change.Kind, subject, IntegrationJson.Serialize(change), correlationId, StateMode.Merge);
    }

    /// <summary>The changed fields of a local entity as a change message, or null when nothing changed.</summary>
    public OutboxMessageData? Changes<TEntity>(EntityType type, TEntity entity, SyncFieldMap<TEntity> map, SyncState state, bool isNew)
    {
        var changed = SyncEngine.Detect(map.Read(entity), state, Now, options.System);
        if (!isNew && changed.Count == 0)
            return null;
        return Change(new EntityChangeV1
        {
            EntityType = type.Name,
            Id = state.GlobalId,
            Kind = isNew ? EventNames.Created : EventNames.Changed,
            Source = options.System,
            ChangedAt = Now,
            Fields = isNew ? map.Read(entity) : changed,
        });
    }

    /// <summary>All mapped fields of an entity with their stamp times: for snapshots and restores.</summary>
    public EntityChangeV1 FullState<TEntity>(EntityType type, TEntity entity, SyncFieldMap<TEntity> map, SyncState state, string kind)
    {
        var fields = map.Read(entity);
        return new EntityChangeV1
        {
            EntityType = type.Name,
            Id = state.GlobalId,
            Kind = kind,
            Source = options.System,
            ChangedAt = Now,
            Fields = fields,
            FieldTimes = fields.Keys.Where(state.Fields.ContainsKey)
                .ToDictionary(k => k, k => state.Fields[k].ChangedAt, StringComparer.Ordinal),
        };
    }

    /// <summary>A deletion (tombstone).</summary>
    public OutboxMessageData Deleted(EntityType type, SyncState state)
    {
        state.DeletedAt = Now;
        state.DeletedBy = options.System;
        return Change(new EntityChangeV1
        {
            EntityType = type.Name, Id = state.GlobalId, Kind = EventNames.Deleted, Source = options.System, ChangedAt = Now,
        });
    }

    /// <summary>A process event with a typed payload (e.g. quotation accepted, order created).</summary>
    public OutboxMessageData Event<T>(EntityType type, Guid id, string eventName, T payload, string? correlationId = null,
        StateMode stateMode = StateMode.None) =>
        Build(type, id, eventName, Subjects.Event(type, id, eventName, options.Enterprise), IntegrationJson.Serialize(payload),
            correlationId, stateMode);

    private OutboxMessageData Build(EntityType type, Guid id, string eventName, string subject, byte[] payload,
        string? correlationId, StateMode stateMode)
    {
        var messageId = Guid.CreateVersion7().ToString("N");
        var now = Now;
        var headers = new Dictionary<string, string>
        {
            [Headers.SpecVersion] = Headers.SpecVersionValue,
            [Headers.Id] = messageId,
            [Headers.Type] = Headers.TypeValue(type, eventName),
            [Headers.Source] = options.SourceValue,
            [Headers.Time] = now.ToString("O"),
            [Headers.Subject] = Subjects.Id(id),
            [Headers.DataContentType] = Headers.JsonContentType,
        };
        if (!string.IsNullOrEmpty(correlationId))
            headers[Headers.CorrelationId] = correlationId;
        return new OutboxMessageData
        {
            Id = Guid.CreateVersion7(),
            Subject = subject,
            MessageId = messageId,
            Type = headers[Headers.Type],
            Payload = payload,
            Headers = headers,
            StateMode = stateMode,
            StateKey = stateMode == StateMode.None ? null : Subjects.StateKey(type, id, options.Enterprise),
            CreatedAt = now,
        };
    }
}
