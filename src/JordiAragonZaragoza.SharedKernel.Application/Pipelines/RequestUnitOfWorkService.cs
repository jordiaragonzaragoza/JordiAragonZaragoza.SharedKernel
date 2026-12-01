namespace JordiAragonZaragoza.SharedKernel.Application.Pipelines
{
    using System;
    using System.Collections.Generic;
    using System.Reflection;
    using System.Threading;
    using System.Threading.Tasks;
    using Ardalis.Result;
    using JordiAragonZaragoza.SharedKernel.Application.Contracts.Interfaces;
    using JordiAragonZaragoza.SharedKernel.Domain.Exceptions;
    using Microsoft.Extensions.Logging;

    public class RequestUnitOfWorkService : IRequestUnitOfWorkService
    {
        private readonly IUnitOfWork unitOfWork;
        private readonly IExecutionContextService executionContextService;
        private readonly ILogger<RequestUnitOfWorkService> logger;

        public RequestUnitOfWorkService(
            IUnitOfWork unitOfWork,
            IExecutionContextService executionContextService,
            ILogger<RequestUnitOfWorkService> logger)
        {
            this.unitOfWork = unitOfWork ?? throw new ArgumentNullException(nameof(unitOfWork));
            this.executionContextService = executionContextService ?? throw new ArgumentNullException(nameof(executionContextService));
            this.logger = logger ?? throw new ArgumentNullException(nameof(logger));
        }

        public async Task<TResponse> HandleWithTransactionAsync<TResponse>(
            Func<CancellationToken, Task<TResponse>> next,
            CancellationToken cancellationToken = default)
            where TResponse : IResult
        {
            ArgumentNullException.ThrowIfNull(next);

            try
            {
                return await this.unitOfWork.ExecuteInTransactionAsync(() => next(cancellationToken), cancellationToken);
            }
            catch (NotFoundException notFoundException)
            {
                this.LogConvertedException<TResponse>(notFoundException, ResultStatus.NotFound);

                var resultType = typeof(Result);
                if (typeof(TResponse).IsGenericType && typeof(TResponse).GetGenericTypeDefinition() == typeof(Result<>))
                {
                    resultType = typeof(Result<>).MakeGenericType(typeof(TResponse).GetGenericArguments()[0]);
                }

                // Get Ardalis.Result.NotFound or Ardalis.Result<T>.NotFound method.
                var notFoundMethod = resultType.GetMethod("NotFound", BindingFlags.Public | BindingFlags.Static, null, [typeof(string[])], null)
                    ?? throw new InvalidOperationException("The 'NotFound' method was not found on type " + typeof(TResponse).FullName);
#pragma warning disable IDE0300
                var result = notFoundMethod.Invoke(resultType, new[] { new[] { notFoundException.Message } })
                    ?? throw new InvalidOperationException("The 'NotFound' method returned null.");
#pragma warning restore IDE0300
                return (TResponse)result;
            }
            catch (BusinessRuleValidationException businessRuleValidationException)
            {
                this.LogConvertedException<TResponse>(businessRuleValidationException, ResultStatus.Invalid);

                var errors = new List<ValidationError>()
                {
                    new()
                    {
                        ErrorMessage = businessRuleValidationException.Message,
                        Identifier = businessRuleValidationException.BrokenRule.GetType().Name,
                        Severity = ValidationSeverity.Error,
                    },
                };

                // Get Ardalis.Result.Invalid(List<ValidationError> validationErrors) or Ardalis.Result<T>.Invalid(List<ValidationError> validationErrors) method.
                var resultInvalidMethod = typeof(TResponse).GetMethod("Invalid", BindingFlags.Static | BindingFlags.Public, null, [typeof(List<ValidationError>)], null)
                    ?? throw new InvalidOperationException("The 'Invalid' method was not found on type " + typeof(TResponse).FullName);

                var result = resultInvalidMethod.Invoke(null, [errors])
                    ?? throw new InvalidOperationException("The 'Invalid' method returned null.");

                return (TResponse)result;
            }
        }

        // The exception is turned into a result, so nothing else would record it. The stack trace is not needed:
        // these are expected domain outcomes, not unexpected failures (those go to the exception handler behaviour).
        private void LogConvertedException<TResponse>(Exception exception, ResultStatus status)
        {
            var context = this.executionContextService.CurrentContext;

            this.logger.LogInformation(
                "{ExceptionType} converted into a {Status} result for {ResponseType}: {Message}. Actor {ActorId}, executor {ExecutorType}, causation {CausationId}.",
                exception.GetType().Name,
                status,
                typeof(TResponse).Name,
                exception.Message,
                context?.ActorId,
                context?.ExecutorType.Name,
                context?.CausationId);
        }
    }
}
