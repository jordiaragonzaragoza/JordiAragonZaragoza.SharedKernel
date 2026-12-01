namespace JordiAragonZaragoza.SharedKernel.Application.Pipelines
{
    using System;
    using System.Collections.ObjectModel;
    using System.Linq;
    using System.Reflection;
    using System.Threading;
    using System.Threading.Tasks;
    using Ardalis.Result;
    using JordiAragonZaragoza.SharedKernel.Application.Attributes;
    using JordiAragonZaragoza.SharedKernel.Application.Contracts.Interfaces;
    using Microsoft.Extensions.Logging;

    public class RequestAuthorizationService<TRequest> : IRequestAuthorizationService<TRequest>
        where TRequest : notnull
    {
        private readonly IAuthorizationService authorizationService;
        private readonly IExecutionContextService executionContextService;

        private readonly ILogger<RequestAuthorizationService<TRequest>> logger;

        public RequestAuthorizationService(
            IAuthorizationService authorizationService,
            IExecutionContextService executionContextService,
            ILogger<RequestAuthorizationService<TRequest>> logger)
        {
            this.authorizationService = authorizationService ?? throw new ArgumentNullException(nameof(authorizationService));
            this.executionContextService = executionContextService ?? throw new ArgumentNullException(nameof(executionContextService));

            this.logger = logger ?? throw new ArgumentNullException(nameof(logger));
        }

        public async Task<Result> TryAuthorizeAsync(TRequest request, CancellationToken cancellationToken = default)
        {
            var requestType = request.GetType();
            var authorizationAttributes = requestType.GetCustomAttributes<AuthorizeAttribute>().ToList();

            // [SystemInitiated]: the system (a worker) may run it. It is evaluated FIRST because it needs no I/O
            // and, when it applies, there is nothing else to check. Together with [Authorize] the two paths are
            // alternatives (OR): when the command does not come through a worker, [Authorize] still has to be
            // satisfied. Alone, the command is system only.
            if (requestType.IsDefined(typeof(SystemInitiatedAttribute), inherit: true))
            {
                var systemResult = this.AuthorizeSystemInitiated();
                if (systemResult.IsSuccess)
                {
                    return systemResult;
                }

                if (authorizationAttributes.Count == 0)
                {
                    this.logger.LogWarning(
                        "{RequestName} is system-initiated only and was not dispatched by a worker.",
                        requestType.Name);

                    return systemResult;
                }
            }

            if (authorizationAttributes.Count == 0)
            {
                // TODO: consider whether this should be a failure instead, to avoid accidentally leaving commands unprotected.
                return Result.Success();
            }

            // One requirement per attribute: the grouping must be preserved so that the roles
            // of one attribute are alternatives (OR) while the attributes are cumulative (AND).
            var requirements = authorizationAttributes
                .Select(attribute => new AuthorizationRequirement(
                    Split(attribute.Roles),
                    Split(attribute.Permissions),
                    Split(attribute.Policies)))
                .ToList()
                .AsReadOnly();

            Guid? resourceId = request is IPolicyResourceRequest resourceRequest
                ? resourceRequest.ResourceId
                : null;

            return await this.authorizationService.AuthorizeAsync(
                requirements,
                resourceId,
                cancellationToken);
        }

        /// <summary>
        /// Splits a comma delimited value. Values are trimmed and empty entries are discarded,
        /// so "a, b" means the same as "a,b" (a leading space would never match).
        /// </summary>
        private static ReadOnlyCollection<string> Split(string? commaSeparated)
            => (commaSeparated?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) ?? [])
                .Distinct(StringComparer.Ordinal)
                .ToList()
                .AsReadOnly();

        /// <summary>
        /// Authorizes the execution of an operation marked as [SystemInitiated]: it is only allowed when it
        /// runs inside a worker (executor type Worker), never when it comes from an API request.
        /// </summary>
        /// <returns>Success when the operation runs inside a worker; Forbidden otherwise.</returns>
        private Result AuthorizeSystemInitiated()
        {
            var currentContext = this.executionContextService.CurrentContext;
            if (currentContext is null)
            {
                return Result.Unauthorized("No execution context.");
            }

            // The executor type is set by the infrastructure (the API middleware always uses Service,
            // the workers use Worker); it never comes from client input. The actor is irrelevant here:
            // a reactor propagates the actor of the original event (usually a user).
            // Not running inside a worker is an expected outcome when the command also declares [Authorize]
            // (a user takes that path), so it is only logged at debug level: the caller decides whether it is a denial.
            if (currentContext.ExecutorType != ExecutorType.Worker)
            {
                this.logger.LogDebug(
                    "Actor {ActorId} is not running inside a worker (executor {Executor} of type {ExecutorType}): the system-initiated path does not apply.",
                    currentContext.ActorId,
                    currentContext.Executor,
                    currentContext.ExecutorType.Name);

                return Result.Forbidden("Access denied.");
            }

            return Result.Success();
        }
    }
}
