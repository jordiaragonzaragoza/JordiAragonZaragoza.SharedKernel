namespace JordiAragonZaragoza.SharedKernel.Infrastructure.EventStore.KurrentDb.Serialization
{
    using System;
    using System.Text;
    using global::KurrentDB.Client;
    using JordiAragonZaragoza.SharedKernel.Application.Contracts.Interfaces;
    using JordiAragonZaragoza.SharedKernel.Domain.Contracts.Interfaces;
    using JordiAragonZaragoza.SharedKernel.Domain.Events;
    using JordiAragonZaragoza.SharedKernel.Helpers;
    using JordiAragonZaragoza.SharedKernel.Infrastructure.EventStore;
    using Newtonsoft.Json;

    public static class SerializerHelper
    {
        private static readonly JsonSerializerSettings SerializerSettings = new()
        {
            ContractResolver = new NonDefaultConstructorContractResolver(),
            MissingMemberHandling = MissingMemberHandling.Ignore,
            NullValueHandling = NullValueHandling.Ignore,
        };

        /// <summary>
        /// Serializes a domain event to the KurrentDB event data.
        /// </summary>
        /// <param name="event">The domain event.</param>
        /// <param name="executionContext">The execution context, stored as the event metadata.</param>
        /// <param name="indexInBatch">
        /// The position of the event among the events that the aggregate writes in the same append. It only matters for
        /// the deterministic id of a caused event: two events of the same type written by the same cause must not
        /// share an id.
        /// </param>
        /// <returns>The event data.</returns>
        public static EventData Serialize(IDomainEvent @event, ExecutionContext? executionContext, int indexInBatch = 0)
        {
            ArgumentNullException.ThrowIfNull(@event);

            var eventId = ResolveEventId(@event, executionContext, indexInBatch);
            if (@event is BaseDomainEvent baseDomainEvent && baseDomainEvent.Id != eventId)
            {
                @event = baseDomainEvent with { Id = eventId };
            }

            var metadata = executionContext is not null
                ? EventStoreMetadata.From(executionContext, @event.DateOccurredOnUtc)
                : null;

            return new EventData(
                eventId: Uuid.FromGuid(eventId),
                type: EventTypeMapper.Instance.ToName(@event.GetType()),
                data: Encoding.UTF8.GetBytes(
                    JsonConvert.SerializeObject(@event, SerializerSettings)),
                metadata: Encoding.UTF8.GetBytes(
                    JsonConvert.SerializeObject(metadata ?? (object)new { }, SerializerSettings)));
        }

        public static (IDomainEvent Event, EventStoreMetadata? Metadata) Deserialize(
            ResolvedEvent resolvedEvent)
        {
            var dataType = EventTypeMapper.Instance.ToType(resolvedEvent.Event.EventType);

            var data = Encoding.UTF8.GetString(resolvedEvent.Event.Data.Span);
            var domainEvent = JsonConvert.DeserializeObject(data, dataType, SerializerSettings)
                ?? throw new InvalidOperationException(
                    $"Deserialization failed for event type '{resolvedEvent.Event.EventType}'.");

            var metadataJson = Encoding.UTF8.GetString(resolvedEvent.Event.Metadata.Span);
            var eventMetadata = DeserializeMetadata(metadataJson);

            if (domainEvent is BaseDomainEvent baseDomainEvent)
            {
                var canonicalId = resolvedEvent.Event.EventId.ToGuid();

                domainEvent = eventMetadata is not null
                    ? baseDomainEvent with { Id = canonicalId, DateOccurredOnUtc = eventMetadata.DateOccurredOnUtc }
                    : baseDomainEvent with { Id = canonicalId };
            }

            return ((IDomainEvent)domainEvent, eventMetadata);
        }

        private static Guid ResolveEventId(IDomainEvent @event, ExecutionContext? executionContext, int indexInBatch)
        {
            // We only generate a deterministic ID for caused events (side effects).
            // If causationId is null, the event comes from the user's direct intent
            // and we use the original event ID (already assigned by the domain).
            if (executionContext?.CausationId is not Guid causationId)
            {
                return @event.Id;
            }

            // Name = persisted event type + aggregate + position in the batch, with the cause as namespace.
            // The same execution of the same cause always produces the same ids, so a repeated write with the same
            // expected revision is recognised by KurrentDB, while two events of the same type written by one cause
            // (in the same batch or in different aggregates) never share an id: the id of an event is also the
            // causation of the events that its own reaction produces.
            var name = $"{EventTypeMapper.Instance.ToName(@event.GetType())}|{@event.AggregateId}|{indexInBatch}";

            return GuidHelper.CreateDeterministicGuid(causationId, name);
        }

        private static EventStoreMetadata? DeserializeMetadata(string metadataJson)
        {
            if (string.IsNullOrWhiteSpace(metadataJson) || metadataJson == "{}")
            {
                return null;
            }

            try
            {
                var metadata = JsonConvert.DeserializeObject<EventStoreMetadata>(
                    metadataJson, SerializerSettings);

                // If required fields are empty, it's either native KurrentDB/Aspire metadata ($traceId/$spanId)
                // or a legacy event without context.
                return metadata?.IsValid() == true ? metadata : null;
            }
            catch (JsonException)
            {
                return null;
            }
        }
    }
}
