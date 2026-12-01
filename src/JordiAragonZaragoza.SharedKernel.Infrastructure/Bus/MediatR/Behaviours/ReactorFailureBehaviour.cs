namespace JordiAragonZaragoza.SharedKernel.Infrastructure.Bus.MediatR.Behaviours
{
    using System;
    using System.Threading;
    using System.Threading.Tasks;
    using Ardalis.Result;
    using global::MediatR;
    using JordiAragonZaragoza.SharedKernel.Application.Contracts.Exceptions;
    using JordiAragonZaragoza.SharedKernel.Application.Contracts.Interfaces;

    /// <summary>
    /// Inside a reactor (a worker reacting to an event) nobody can receive a failed result: the policy that
    /// dispatched the command would ignore it and the event would be acknowledged, losing the reaction silently.
    /// This behaviour turns a failed result into a <see cref="CommandFailedException"/> so the subscription can
    /// NACK the event (retry or park). It does nothing for API requests nor for scheduled jobs.
    /// <para>
    /// It must be registered OUTSIDE the unit of work behaviour (to see the results that it builds from
    /// NotFound and business rule exceptions) and INSIDE the exception handler behaviour (so the failure is logged).
    /// </para>
    /// </summary>
    /// <typeparam name="TRequest">The command type.</typeparam>
    /// <typeparam name="TResponse">The result type.</typeparam>
    public sealed class ReactorFailureBehaviour<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
        where TRequest : IRequest<TResponse>
        where TResponse : IResult
    {
        private readonly IRequestReactorFailureService<TRequest> service;

        public ReactorFailureBehaviour(IRequestReactorFailureService<TRequest> service)
        {
            this.service = service ?? throw new ArgumentNullException(nameof(service));
        }

        public Task<TResponse> Handle(
            TRequest request,
            RequestHandlerDelegate<TResponse> next,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(next);

            return this.service.ExecuteWithReactorFailureHandlingAsync(
                request,
                _ => next(cancellationToken),
                cancellationToken);
        }
    }
}
