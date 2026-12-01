namespace JordiAragonZaragoza.SharedKernel.UnitTests.Infrastructure.Bus
{
    using System;
    using System.Threading;
    using System.Threading.Tasks;
    using Ardalis.Result;
    using AwesomeAssertions;
    using global::MediatR;
    using JordiAragonZaragoza.SharedKernel.Application.Contracts.Exceptions;
    using JordiAragonZaragoza.SharedKernel.Application.Contracts.Interfaces;
    using JordiAragonZaragoza.SharedKernel.Application.Pipelines;
    using JordiAragonZaragoza.SharedKernel.Infrastructure.Bus.MediatR.Behaviours;
    using Xunit;

    using ExecutionContext = JordiAragonZaragoza.SharedKernel.Application.Contracts.Interfaces.ExecutionContext;

    public sealed class ReactorFailureBehaviourTests
    {
        [Fact]
        public async Task Handle_WhenTheCommandSucceeds_ShouldReturnTheResponse()
        {
            var sut = CreateSut(ReactionContext());

            var response = await sut.Handle(new TestCommand(), _ => Task.FromResult(Result.NoContent()), CancellationToken.None);

            response.IsSuccess.Should().BeTrue();
        }

        [Fact]
        public async Task Handle_WhenItFailsInsideAReaction_ShouldThrowCommandFailedException()
        {
            var sut = CreateSut(ReactionContext());

            var act = () => sut.Handle(new TestCommand(), _ => Task.FromResult(Result.NotFound("Auditorium not found")), CancellationToken.None);

            var exception = (await act.Should().ThrowAsync<CommandFailedException>()).Which;
            exception.Status.Should().Be(ResultStatus.NotFound);
            exception.CommandName.Should().Be(nameof(TestCommand));
            exception.Errors.Should().Contain("Auditorium not found");
        }

        [Fact]
        public async Task Handle_WhenItFailsFromAnApiRequest_ShouldReturnTheFailure()
        {
            var sut = CreateSut(ApiContext());

            var response = await sut.Handle(new TestCommand(), _ => Task.FromResult(Result.NotFound()), CancellationToken.None);

            response.Status.Should().Be(ResultStatus.NotFound);
        }

        [Fact]
        public async Task Handle_WhenItFailsInsideAJobWithoutCausation_ShouldReturnTheFailure()
        {
            var sut = CreateSut(JobContext());

            var response = await sut.Handle(new TestCommand(), _ => Task.FromResult(Result.NotFound()), CancellationToken.None);

            response.Status.Should().Be(ResultStatus.NotFound);
        }

        [Theory]
        [InlineData(ResultStatus.Invalid, true)]
        [InlineData(ResultStatus.Forbidden, true)]
        [InlineData(ResultStatus.Unauthorized, true)]
        [InlineData(ResultStatus.NotFound, false)]
        [InlineData(ResultStatus.Conflict, false)]
        [InlineData(ResultStatus.Error, false)]
        public void IsPermanent_ShouldBeTrueOnlyForDeterministicFailures(ResultStatus status, bool expected)
        {
            var exception = new CommandFailedException(nameof(TestCommand), status, ["error"]);

            exception.IsPermanent.Should().Be(expected);
        }

        private static ReactorFailureBehaviour<TestCommand, Result> CreateSut(ExecutionContext context)
            => new(new RequestReactorFailureService<TestCommand>(new FakeExecutionContextService(context)));

        private static ExecutionContext ReactionContext()
            => Context(ExecutorType.Worker, causationId: Guid.NewGuid());

        private static ExecutionContext JobContext()
            => Context(ExecutorType.Worker, causationId: null);

        private static ExecutionContext ApiContext()
            => Context(ExecutorType.Service, causationId: null);

        private static ExecutionContext Context(ExecutorType executorType, Guid? causationId)
            => new(
                ExecutionContext.CreateUserActorId(Guid.NewGuid()),
                ActorType.User,
                "test-service",
                executorType,
                Guid.NewGuid(),
                causationId,
                new ScopeContext(Guid.NewGuid(), null, null));

        private sealed record TestCommand : IRequest<Result>;

        private sealed class FakeExecutionContextService(ExecutionContext? context) : IExecutionContextService
        {
            public ExecutionContext? CurrentContext { get; } = context;

            public void SetExecutionContext(ExecutionContext executionContext)
            {
            }

            public void OverrideExecutionContext(ExecutionContext executionContext)
            {
            }

            public void ClearExecutionContext()
            {
            }
        }
    }
}
