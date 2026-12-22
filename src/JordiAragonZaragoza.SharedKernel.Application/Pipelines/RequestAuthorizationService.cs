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
        private readonly ILogger<RequestAuthorizationService<TRequest>> logger;

        public RequestAuthorizationService(
            IAuthorizationService authorizationService,
            ILogger<RequestAuthorizationService<TRequest>> logger)
        {
            this.authorizationService = authorizationService ?? throw new ArgumentNullException(nameof(authorizationService));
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
                var systemResult = await this.authorizationService.AuthorizeSystemInitiatedAsync(cancellationToken);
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

            if (authorizationAttributes.Count > 0)
            {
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

                var requirementsResult = await this.authorizationService.AuthorizeAsync(
                    requirements,
                    resourceId,
                    cancellationToken);

                if (!requirementsResult.IsSuccess)
                {
                    return requirementsResult;
                }
            }

            // A request that administers access is also checked against the scope it acts on and what it grants.
            // It comes after the requirements: whoever is not even allowed to try it does not get to this point.
            if (request is IAccessAdministrationRequest accessAdministrationRequest)
            {
                return await this.authorizationService.AuthorizeAccessAdministrationAsync(
                    accessAdministrationRequest,
                    cancellationToken);
            }

            return Result.Success();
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
    }
}
