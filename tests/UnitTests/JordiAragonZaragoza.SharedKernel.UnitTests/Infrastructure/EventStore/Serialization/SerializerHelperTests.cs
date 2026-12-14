namespace JordiAragonZaragoza.SharedKernel.UnitTests.Infrastructure.EventStore.Serialization
{
    using System;
    using AwesomeAssertions;
    using JordiAragonZaragoza.SharedKernel.Application.Contracts.Interfaces;
    using JordiAragonZaragoza.SharedKernel.Domain.Events;
    using JordiAragonZaragoza.SharedKernel.Infrastructure.EventStore.KurrentDb.Serialization;
    using Xunit;

    using ExecutionContext = JordiAragonZaragoza.SharedKernel.Application.Contracts.Interfaces.ExecutionContext;

    public sealed class SerializerHelperTests
    {
        [Fact]
        public void Serialize_WithoutCausation_ShouldKeepTheIdOfTheDomainEvent()
        {
            var domainEvent = new TestEvent(Guid.NewGuid());

            var data = SerializerHelper.Serialize(domainEvent, Context(causationId: null));

            data.EventId.ToGuid().Should().Be(domainEvent.Id);
        }

        [Fact]
        public void Serialize_ForTheSameCauseAggregateAndPosition_ShouldBeDeterministic()
        {
            var cause = Guid.NewGuid();
            var aggregateId = Guid.NewGuid();

            var first = SerializerHelper.Serialize(new TestEvent(aggregateId), Context(cause), 0);
            var second = SerializerHelper.Serialize(new TestEvent(aggregateId), Context(cause), 0);

            first.EventId.Should().Be(second.EventId);
        }

        [Fact]
        public void Serialize_ForEventsOfTheSameTypeInTheSameBatch_ShouldGiveEachOneItsOwnId()
        {
            var cause = Guid.NewGuid();
            var aggregateId = Guid.NewGuid();

            var first = SerializerHelper.Serialize(new TestEvent(aggregateId), Context(cause), 0);
            var second = SerializerHelper.Serialize(new TestEvent(aggregateId), Context(cause), 1);

            first.EventId.Should().NotBe(second.EventId);
        }

        [Fact]
        public void Serialize_ForTheSameCauseInDifferentAggregates_ShouldGiveDifferentIds()
        {
            var cause = Guid.NewGuid();

            var first = SerializerHelper.Serialize(new TestEvent(Guid.NewGuid()), Context(cause), 0);
            var second = SerializerHelper.Serialize(new TestEvent(Guid.NewGuid()), Context(cause), 0);

            first.EventId.Should().NotBe(second.EventId);
        }

        [Fact]
        public void Serialize_ForDifferentCauses_ShouldGiveDifferentIds()
        {
            var aggregateId = Guid.NewGuid();

            var first = SerializerHelper.Serialize(new TestEvent(aggregateId), Context(Guid.NewGuid()), 0);
            var second = SerializerHelper.Serialize(new TestEvent(aggregateId), Context(Guid.NewGuid()), 0);

            first.EventId.Should().NotBe(second.EventId);
        }

        private static ExecutionContext Context(Guid? causationId)
            => new(
                ExecutionContext.CreateServiceActorId("tests"),
                ActorType.System,
                "tests",
                ExecutorType.Worker,
                Guid.NewGuid(),
                causationId,
                new ScopeContext(Guid.NewGuid(), null, null));

        private sealed record TestEvent(Guid AggregateId) : BaseDomainEvent(AggregateId);
    }
}
