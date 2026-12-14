namespace JordiAragonZaragoza.SharedKernel.Presentation.HttpRestfulApi.Middlewares
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Threading.Tasks;
    using JordiAragonZaragoza.SharedKernel.Application.Contracts;
    using JordiAragonZaragoza.SharedKernel.Application.Contracts.Interfaces;
    using JordiAragonZaragoza.SharedKernel.Infrastructure.Contracts;
    using JordiAragonZaragoza.SharedKernel.Presentation.HttpRestfulApi.Contracts;
    using Microsoft.AspNetCore.Http;
    using Microsoft.Extensions.Logging;

    using IAllowAnonymous = Microsoft.AspNetCore.Authorization.IAllowAnonymous;

    public sealed class ExecutionContextMiddleware
    {
        private readonly RequestDelegate next;
        private readonly ILogger<ExecutionContextMiddleware> logger;

        public ExecutionContextMiddleware(RequestDelegate next, ILogger<ExecutionContextMiddleware> logger)
        {
            this.next = next ?? throw new ArgumentNullException(nameof(next));
            this.logger = logger ?? throw new ArgumentNullException(nameof(logger));
        }

        public async Task InvokeAsync(
            HttpContext context,
            IExecutionContextService executionContextService,
            IAuthorizationService authorizationService,
            IServiceIdentityProvider serviceIdentityProvider,
            IUserIdentifierResolver userIdentifierResolver)
        {
            ArgumentNullException.ThrowIfNull(context);
            ArgumentNullException.ThrowIfNull(executionContextService);
            ArgumentNullException.ThrowIfNull(authorizationService);
            ArgumentNullException.ThrowIfNull(serviceIdentityProvider);
            ArgumentNullException.ThrowIfNull(userIdentifierResolver);

            if (AnonymousRequestHelper.IsInfrastructureEndpoint(context))
            {
                await this.next(context);
                return;
            }

            var cancellationToken = context.RequestAborted;

            // The correlation id is always generated here, never read from the request: it ends up in the logs and in
            // the metadata of every event of the chain (the audit trail), so a caller must not be able to choose it or
            // to reuse the one of another flow. It is returned in the x-correlation-id response header so a caller can
            // quote it. To link a call with an external system, model it as an explicit external reference
            // (a webhook delivery id in the payload), not as the internal correlation.
            var correlationId = Guid.CreateVersion7();
            string executor = serviceIdentityProvider.GetName();

            var actor = ResolveActor(context, userIdentifierResolver);
            if (actor is null)
            {
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                await context.Response.WriteAsJsonAsync(
                    new { error = "unauthorized", message = "Authentication is required." },
                    cancellationToken);
                return;
            }

            var (actorId, actorType) = actor.Value;

            // For external actors (registration, webhooks) the tenant can come
            // in the body/route or in the header. If it doesn't come, we use the system tenant as a fallback
            //  — each endpoint decides if it requires it.
            var tenantId = ResolveTenantId(context);

            if (tenantId == Guid.Empty && actorType != ActorType.External)
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                await context.Response.WriteAsJsonAsync(
                    new { error = "invalid_tenant", message = "x-tenant-id header is required." },
                    cancellationToken);
                return;
            }

            var effectiveTenantId = tenantId == Guid.Empty
                ? SystemConstants.SystemTenantId
                : tenantId;

            var partitionId = ResolveOptionalGuid(context, "x-partition-id");
            var domainId = ResolveOptionalGuid(context, "x-domain-id");

            using (this.logger.BeginScope(new Dictionary<string, object?>
            {
                ["CorrelationId"] = correlationId,
                ["ActorId"] = actorId,
                ["ActorType"] = actorType.Name,
                ["Executor"] = executor,
                ["ExecutorType"] = ExecutorType.Service.Name,
                ["TenantId"] = effectiveTenantId,
                ["PartitionId"] = partitionId,
                ["DomainId"] = domainId,
            }))
            {
                var scopeContext = new ScopeContext(effectiveTenantId, partitionId, domainId);

                // A request that comes through the API is never caused by an event: the causation id is null.
                // It is not read from the request because it drives the deterministic ids of the events that
                // the request produces, so it can only be set by the infrastructure of the workers.
                var executionContext = new ExecutionContext(
                    actorId,
                    actorType,
                    executor,
                    ExecutorType.Service,
                    correlationId,
                    causationId: null,
                    scopeContext);

                // Scope validation only applies to known User actors.
                // External actors do not have a userId in our system yet.
                if (actorType == ActorType.User)
                {
                    var accessResult = await authorizationService.ValidateScopeAsync(
                        userId: executionContext.GetUserActorId(),
                        scope: scopeContext,
                        cancellationToken);

                    if (!accessResult.IsSuccess)
                    {
                        this.logger.LogWarning(
                            "Authorization failed for Actor {ActorId} on Tenant {TenantId}",
                            actorId,
                            effectiveTenantId);

                        context.Response.StatusCode = StatusCodes.Status403Forbidden;
                        await context.Response.WriteAsJsonAsync(
                            new
                            {
                                error = "forbidden",
                                message = accessResult.Errors.FirstOrDefault()?.ToString() ?? "Access denied.",
                            },
                            cancellationToken);
                        return;
                    }
                }

                executionContextService.SetExecutionContext(executionContext);

                context.Response.OnStarting(() =>
                {
                    context.Response.Headers.TryAdd("x-correlation-id", correlationId.ToString());
                    return Task.CompletedTask;
                });

                try
                {
                    await this.next(context);
                }
                finally
                {
                    executionContextService.ClearExecutionContext();
                }
            }
        }

        /// <summary>
        /// Returns the actor identity. For authenticated users, extracts the 'oid' claim.
        /// For unauthenticated requests (register, webhooks), returns an External actor
        /// derived from the client IP — providing traceability without a JWT.
        /// </summary>
        private static (string ActorId, ActorType ActorType)? ResolveActor(
            HttpContext context,
            IUserIdentifierResolver resolver)
        {
            // If the user is authenticated, we expect an claim to identify them.
            if (context.User?.Identity?.IsAuthenticated == true)
            {
                return resolver.TryResolve(context.User, out var userId)
                    ? (ExecutionContext.CreateUserActorId(userId), ActorType.User)
                    : null;
            }

            // No JWT: only allow External if the endpoint explicitly declares it.
            var endpoint = context.GetEndpoint();
            var allowsAnonymous = endpoint?.Metadata.GetMetadata<IAllowAnonymous>() is not null;

            if (!allowsAnonymous)
            {
                return null;
            }

            var clientIp = context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
            return (ExecutionContext.CreateExternalActorId(clientIp), ActorType.External);
        }

        private static Guid ResolveTenantId(HttpContext context)
        {
            var header = context.Request.Headers["x-tenant-id"].FirstOrDefault();
            return Guid.TryParse(header, out var parsed) && parsed != Guid.Empty ? parsed : Guid.Empty;
        }

        private static Guid? ResolveOptionalGuid(HttpContext context, string headerName)
        {
            var header = context.Request.Headers[headerName].FirstOrDefault();
            return Guid.TryParse(header, out var parsed) && parsed != Guid.Empty ? parsed : null;
        }
    }
}
