namespace JordiAragonZaragoza.SharedKernel.Infrastructure.EventStore.KurrentDb
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Threading;
    using System.Threading.Tasks;
    using Ardalis.Result;
    using global::KurrentDB.Client;
    using Grpc.Core;
    using JordiAragonZaragoza.SharedKernel.Application.Contracts.Interfaces;
    using JordiAragonZaragoza.SharedKernel.Contracts.Events;
    using JordiAragonZaragoza.SharedKernel.Domain.Contracts.Interfaces;
    using JordiAragonZaragoza.SharedKernel.Infrastructure.EventStore.KurrentDb.Serialization;
    using Microsoft.Extensions.Logging;

    /// <summary>
    /// Event store and unit of work over KurrentDB.
    /// <para>
    /// The aggregates are buffered in memory and written when the OUTERMOST
    /// <see cref="ExecuteInTransactionAsync{TResponse}"/> finishes successfully, in ONE atomic multi-stream append:
    /// either every stream is updated or none is. A failure before the flush (a business rule, a not found) leaves
    /// nothing written, and so does an optimistic concurrency conflict on any of the streams.
    /// </para>
    /// <para>
    /// What the atomic append does not remove: the event can still be delivered again after a successful flush
    /// (the acknowledgement may be lost), so the commands dispatched by reactors must be idempotent.
    /// </para>
    /// </summary>
    public class KurrentDbEventStore : IEventStore, IUnitOfWork
    {
        // Pause before repeating an append that the server answered with a timeout.
        private static readonly TimeSpan RetryDelay = TimeSpan.FromMilliseconds(500);

        private readonly List<IEventSourcedAggregateRoot<IEntityId>> pendingChanges = [];
        private readonly KurrentDBClient eventStoreClient;
        private readonly IExecutionContextService executionContextService;

        private readonly ILogger<KurrentDbEventStore> logger;

        // Depth of the nested ExecuteInTransactionAsync calls (a reactor wraps the processing of an event and every
        // command it dispatches opens its own unit of work). Only the outermost one flushes.
        private int transactionDepth;

        public KurrentDbEventStore(
            KurrentDBClient eventStoreClient,
            IExecutionContextService executionContextService,
            ILogger<KurrentDbEventStore> logger)
        {
            this.eventStoreClient = eventStoreClient ?? throw new ArgumentNullException(nameof(eventStoreClient));
            this.executionContextService = executionContextService ?? throw new ArgumentNullException(nameof(executionContextService));
            this.logger = logger ?? throw new ArgumentNullException(nameof(logger));
        }

        public IEnumerable<IEventsContainer<IEvent>> EventableEntities
            => this.pendingChanges.AsReadOnly();

        public async Task<TAggregate?> LoadAggregateAsync<TAggregate, TId>(TId aggregateId, CancellationToken cancellationToken = default)
            where TAggregate : class, IEventSourcedAggregateRoot<TId>
            where TId : class, IEntityId
        {
            ArgumentNullException.ThrowIfNull(aggregateId, nameof(aggregateId));

            var tenantId = this.executionContextService.CurrentContext?.ScopeContext.TenantId;

            var readResult = this.eventStoreClient.ReadStreamAsync(
                Direction.Forwards,
                StreamNameMapper.ToStreamId<TAggregate>(aggregateId, tenantId),
                StreamPosition.Start,
                cancellationToken: cancellationToken);

            if (await readResult.ReadState.ConfigureAwait(false) == ReadState.StreamNotFound)
            {
                return null;
            }

            // If this reflection causes performance issues, use a public constructors on aggregates if its required.
            var aggregate = Activator.CreateInstance(typeof(TAggregate), true) as TAggregate;

            var domainEvents = new List<IDomainEvent>();
            await foreach (var resolvedEvent in readResult)
            {
                var (domainEvent, _) = SerializerHelper.Deserialize(resolvedEvent);
                domainEvents.Add(domainEvent);
            }

            if (aggregate != null)
            {
                this.logger.LogInformation("Loading events for the aggregate: {Aggregate}", aggregate.ToString());

                aggregate.Load(domainEvents);
            }

            return aggregate;
        }

        public void AppendChanges<TAggregate, TId>(TAggregate aggregate)
            where TAggregate : class, IEventSourcedAggregateRoot<TId>
            where TId : class, IEntityId
        {
            this.pendingChanges.Add(aggregate);
        }

        /// <summary>
        /// Writes the events of every pending aggregate in a single atomic multi-stream append.
        /// </summary>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <returns>A task representing the operation.</returns>
        public async Task SaveChangesAsync(CancellationToken cancellationToken = default)
        {
            var executionContext = this.executionContextService.CurrentContext;
            var tenantId = executionContext?.ScopeContext.TenantId;

            var requests = new List<AppendStreamRequest>();
            var aggregatesToWrite = new List<IEventSourcedAggregateRoot<IEntityId>>();
            var streamNames = new HashSet<string>(StringComparer.Ordinal);

            // The same instance can be pending more than once (two commands over the same aggregate in one
            // unit of work): compare by reference, the entities may override Equals by id.
            foreach (var aggregate in this.pendingChanges.Distinct<IEventSourcedAggregateRoot<IEntityId>>(ReferenceEqualityComparer.Instance))
            {
                // The position of the event inside the batch is part of the deterministic id of a caused event, so
                // several events of the same type written by the same cause do not share an id.
                var events = aggregate.Events
                    .Select((@event, index) => SerializerHelper.Serialize(@event, executionContext, index))
                    .ToArray();

                if (events.Length == 0)
                {
                    continue;
                }

                var streamName = StreamNameMapper.ToStreamId(aggregate.GetType(), aggregate.Id, tenantId);

                // Two instances of the same aggregate loaded in one unit of work would be two writes to one stream
                // with the same expected revision: a programming error, not something to resolve silently.
                if (!streamNames.Add(streamName))
                {
                    throw new InvalidOperationException(
                        $"Two instances of the aggregate stream '{streamName}' are pending in the same unit of work.");
                }

                var expectedState = aggregate.Version is null
                    ? StreamState.NoStream
                    : StreamState.StreamRevision((ulong)aggregate.Version);

                foreach (var @event in events)
                {
                    this.logger.LogInformation("Persisting event: {Event} for stream: {StreamName}", @event.ToString(), streamName);
                }

                requests.Add(new AppendStreamRequest(streamName, expectedState, events));
                aggregatesToWrite.Add(aggregate);
            }

            if (requests.Count > 0)
            {
                // Atomic: every stream is updated or none is. A conflict on any stream (optimistic concurrency)
                // makes the whole append fail and the exception propagates, so the caller can retry from a clean state.
                await this.AppendAtomicallyAsync(requests, cancellationToken);
            }

            foreach (var aggregate in aggregatesToWrite)
            {
                aggregate.ClearEvents();
            }

            this.pendingChanges.Clear();
        }

        public async Task<TResponse> ExecuteInTransactionAsync<TResponse>(Func<Task<TResponse>> operation, CancellationToken cancellationToken = default)
            where TResponse : IResult
        {
            ArgumentNullException.ThrowIfNull(operation, nameof(operation));

            this.transactionDepth++;
            try
            {
                var response = await operation();

                // A nested unit of work (the command of a reactor inside the processing of an event) does not
                // flush: it leaves the pending changes to the outermost one, so every handler of the event is
                // written together or not at all.
                if (this.transactionDepth == 1
                    && response.Status is ResultStatus.Ok or ResultStatus.NoContent or ResultStatus.Created)
                {
                    await this.SaveChangesAsync(cancellationToken);
                }

                return response;
            }
            finally
            {
                this.transactionDepth--;
            }
        }

        private static async IAsyncEnumerable<AppendStreamRequest> ToAsyncEnumerableAsync(IReadOnlyList<AppendStreamRequest> requests)
        {
            foreach (var request in requests)
            {
                yield return request;
            }

            await Task.CompletedTask;
        }

        // Two consumers that flush the same changes at the same time (a redelivery while the first delivery is still being
        // processed) send the same event ids with the same expected revisions. The server stores them once, but answers
        // the second append with a timeout while it waits for the first to commit. A timeout is ambiguous (the commit may
        // or may not have happened), and repeating the SAME requests is safe: same ids and same expected revisions are
        // recognised as a repeated write. One repetition is enough: the first append has committed by then.
        private async Task AppendAtomicallyAsync(List<AppendStreamRequest> requests, CancellationToken cancellationToken)
        {
            try
            {
                _ = await this.eventStoreClient.MultiStreamAppendAsync(ToAsyncEnumerableAsync(requests), cancellationToken);
            }
            catch (RpcException exception) when (exception.StatusCode == StatusCode.DeadlineExceeded)
            {
                this.logger.LogWarning(
                    exception,
                    "The atomic append of {StreamCount} streams timed out. Repeating it once: it is idempotent.",
                    requests.Count);

                await Task.Delay(RetryDelay, cancellationToken);

                _ = await this.eventStoreClient.MultiStreamAppendAsync(ToAsyncEnumerableAsync(requests), cancellationToken);
            }
        }
    }
}
