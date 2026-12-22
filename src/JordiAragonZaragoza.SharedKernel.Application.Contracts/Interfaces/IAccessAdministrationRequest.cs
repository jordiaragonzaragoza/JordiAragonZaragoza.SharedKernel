namespace JordiAragonZaragoza.SharedKernel.Application.Contracts.Interfaces
{
    using System.Collections.Generic;

    /// <summary>
    /// A request that changes who can do what over a scope (grant or revoke access, assign or remove roles and
    /// permissions). Passing the [Authorize] requirements is not enough for them: the scope they act on and what they
    /// grant must stay within what the caller can administer (see
    /// <see cref="IAuthorizationService.AuthorizeAccessAdministrationAsync"/>), otherwise an administrator of one cinema
    /// could grant themselves access over the whole tenant.
    /// </summary>
    public interface IAccessAdministrationRequest
    {
        /// <summary>
        /// Gets the scope (tenant, partition, domain) whose access is changed.
        /// Null means every scope of the tenant of the request (for instance removing a user altogether).
        /// </summary>
        ScopeContext? TargetScope { get; }

        /// <summary>
        /// Gets the roles that the request gives. Empty when it only takes access away.
        /// </summary>
        IReadOnlyCollection<string> RolesToGrant { get; }

        /// <summary>
        /// Gets the permissions that the request gives. Empty when it only takes access away.
        /// </summary>
        IReadOnlyCollection<string> PermissionsToGrant { get; }
    }
}
