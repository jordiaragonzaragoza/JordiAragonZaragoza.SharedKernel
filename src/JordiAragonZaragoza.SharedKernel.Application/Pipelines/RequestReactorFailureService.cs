namespace JordiAragonZaragoza.SharedKernel.Application.Pipelines
{
    using System;
    using System.Linq;
    using System.Threading;
    using System.Threading.Tasks;
    using Ardalis.Result;
    using JordiAragonZaragoza.SharedKernel.Application.Contracts.Exceptions;
    using JordiAragonZaragoza.SharedKernel.Application.Contracts.Interfaces;

    using ExecutionContext = JordiAragonZaragoza.SharedKernel.Application.Contracts.Interfaces.ExecutionContext;

    public class RequestReactorFailureService<TRequest> : IRequestReactorFailureService<TRequest>
        where TRequest : notnull
    {
        private readonly IExecutionContextService executionContextService;

        public RequestReactorFailureService(IExecutionContextService executionContextService)
        {
            this.executionContextService = executionContextService ?? throw new ArgumentNullException(nameof(executionContextService));
        }

        public async Task<TResponse> ExecuteWithReactorFailureHandlingAsync<TResponse>(
            TRequest request,
            Func<CancellationToken, Task<TResponse>> next,
            CancellationToken cancellationToken = default)
            where TResponse : IResult
        {
            ArgumentNullException.ThrowIfNull(request);
            ArgumentNullException.ThrowIfNull(next);

            var response = await next(cancellationToken);

            if (response.Status is ResultStatus.Ok or ResultStatus.Created or ResultStatus.NoContent
                || !IsReaction(this.executionContextService.CurrentContext))
            {
                return response;
            }

            var errors = response.Errors
                .Concat(response.ValidationErrors.Select(error => error.ErrorMessage))
                .ToList();

            throw new CommandFailedException(typeof(TRequest).Name, response.Status, errors);
        }

        private static bool IsReaction(ExecutionContext? context)
            => context is not null
            && context.ExecutorType == ExecutorType.Worker
            && context.CausationId.HasValue;
    }
}