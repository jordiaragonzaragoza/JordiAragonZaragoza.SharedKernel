namespace JordiAragonZaragoza.SharedKernel.UnitTests.Infrastructure.EventStore
{
    using System;
    using AwesomeAssertions;
    using JordiAragonZaragoza.SharedKernel.Application.Contracts.Interfaces;
    using JordiAragonZaragoza.SharedKernel.Infrastructure.EventStore;
    using Xunit;

    using ExecutionContext = JordiAragonZaragoza.SharedKernel.Application.Contracts.Interfaces.ExecutionContext;

    public sealed class EventStoreMetadataTests
    {
        [Fact]
        public void ToProcessingExecutionContext_WithWorkerExecutor_ShouldKeepTheActorAndRunAsTheWorker()
        {
            var original = ApiContext();
            var metadata = EventStoreMetadata.From(original, DateTimeOffset.UtcNow);
            var causationId = Guid.NewGuid();

            var result = metadata.ToProcessingExecutionContext(
                causationId,
                "cinema-reservation-worker-reactor",
                ExecutorType.Worker);

            result.Should().NotBeNull();
            result.ActorId.Should().Be(original.ActorId);
            result.ActorType.Should().Be(ActorType.User);
            result.CorrelationId.Should().Be(original.CorrelationId);
            result.ScopeContext.Should().Be(original.ScopeContext);
            result.CausationId.Should().Be(causationId);
            result.Executor.Should().Be("cinema-reservation-worker-reactor");
            result.ExecutorType.Should().Be(ExecutorType.Worker);
        }

        private static ExecutionContext ApiContext()
            => new(
                ExecutionContext.CreateUserActorId(Guid.NewGuid()),
                ActorType.User,
                "cinema-reservation-api-command",
                ExecutorType.Service,
                Guid.NewGuid(),
                null,
                new ScopeContext(Guid.NewGuid(), null, null));
    }
}
