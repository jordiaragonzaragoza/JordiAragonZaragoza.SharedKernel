namespace JordiAragonZaragoza.SharedKernel.Application.Contracts.Interfaces
{
    using System;
    using System.Collections.Generic;
    using System.Threading;
    using System.Threading.Tasks;
    using Ardalis.Result;

    public interface IAuthorizationService
    {
        /// <summary>
        /// Checks that the user has at least one assignment covering the scope.
        /// </summary>
        /// <param name="userId">The user to check.</param>
        /// <param name="scope">The requested scope (tenant, partition, cinema).</param>
        /// <param name="cancellationToken">A cancellation token.</param>
        /// <returns>Success when the user can act in the scope; Forbidden otherwise.</returns>
        Task<Result> ValidateScopeAsync(Guid userId, ScopeContext scope, CancellationToken cancellationToken = default);

        /// <summary>
        /// Authorizes the current actor against the requirements declared by the [Authorize] attributes.
        /// All the requirements must be satisfied (one requirement per attribute).
        /// </summary>
        /// <param name="requirements">One requirement per [Authorize] attribute.</param>
        /// <param name="resourceId">The resource the request refers to, used by policies.</param>
        /// <param name="cancellationToken">A cancellation token.</param>
        /// <returns>Success when every requirement is satisfied; otherwise the failing result.</returns>
        Task<Result> AuthorizeAsync(
            IReadOnlyCollection<AuthorizationRequirement> requirements,
            Guid? resourceId,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Authorizes the execution of an operation marked as [SystemInitiated]: it is only allowed when it
        /// runs inside a worker (executor type Worker), never when it comes from an API request.
        /// </summary>
        /// <param name="cancellationToken">A cancellation token.</param>
        /// <returns>Success when the operation runs inside a worker; Forbidden otherwise.</returns>
        Task<Result> AuthorizeSystemInitiatedAsync(CancellationToken cancellationToken = default);

        /// <summary>
        /// Authorizes a request that administers access: the scope it acts on must be inside the scope of the request
        /// (the one the caller operates in), and the roles and permissions that it grants must be ones that the caller
        /// is allowed to delegate. It is evaluated after the [Authorize] requirements.
        /// </summary>
        /// <param name="request">The request that administers access.</param>
        /// <param name="cancellationToken">A cancellation token.</param>
        /// <returns>Success when the caller can administer it; Forbidden otherwise.</returns>
        Task<Result> AuthorizeAccessAdministrationAsync(
            IAccessAdministrationRequest request,
            CancellationToken cancellationToken = default);
    }
}
