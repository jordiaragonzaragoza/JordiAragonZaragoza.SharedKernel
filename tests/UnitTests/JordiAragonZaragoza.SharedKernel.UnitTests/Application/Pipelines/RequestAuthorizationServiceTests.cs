namespace JordiAragonZaragoza.SharedKernel.UnitTests.Application.Pipelines
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Threading;
    using System.Threading.Tasks;
    using Ardalis.Result;
    using AwesomeAssertions;
    using JordiAragonZaragoza.SharedKernel.Application.Attributes;
    using JordiAragonZaragoza.SharedKernel.Application.Contracts.Interfaces;
    using JordiAragonZaragoza.SharedKernel.Application.Pipelines;
    using Microsoft.Extensions.Logging.Abstractions;
    using Xunit;

    public sealed class RequestAuthorizationServiceTests
    {
        [Fact]
        public async Task TryAuthorizeAsync_WhenRolesInOneAttribute_ShouldBeAlternativesOfOneRequirement()
        {
            var authorization = new CapturingAuthorizationService();
            var sut = CreateSut<SingleAttributeRequest>(authorization);

            await sut.TryAuthorizeAsync(new SingleAttributeRequest());

            var requirement = authorization.Captured.Should().ContainSingle().Subject;
            requirement.AnyOfRoles.Should().BeEquivalentTo("Admin", "Manager");
            requirement.AllOfPermissions.Should().BeEquivalentTo("a:x", "b:x");
            requirement.AllOfPolicies.Should().BeEquivalentTo("P1");
        }

        [Fact]
        public async Task TryAuthorizeAsync_WhenSeveralAttributes_ShouldProduceOneRequirementEach()
        {
            var authorization = new CapturingAuthorizationService();
            var sut = CreateSut<TwoAttributesRequest>(authorization);

            await sut.TryAuthorizeAsync(new TwoAttributesRequest());

            authorization.Captured.Should().HaveCount(2);
            authorization.Captured.Select(requirement => requirement.AnyOfRoles.Single())
                .Should().BeEquivalentTo("Admin", "Auditor");
        }

        [Fact]
        public async Task TryAuthorizeAsync_WhenNoAttribute_ShouldSucceedWithoutCallingTheService()
        {
            var authorization = new CapturingAuthorizationService();
            var sut = CreateSut<NoAttributeRequest>(authorization);

            var result = await sut.TryAuthorizeAsync(new NoAttributeRequest());

            result.IsSuccess.Should().BeTrue();
            authorization.Captured.Should().BeEmpty();
            authorization.SystemInitiatedChecks.Should().Be(0);
        }

        [Fact]
        public async Task TryAuthorizeAsync_WhenValuesHaveSpacesOrEmptyEntries_ShouldTrimAndDiscardThem()
        {
            var authorization = new CapturingAuthorizationService();
            var sut = CreateSut<MessyAttributeRequest>(authorization);

            await sut.TryAuthorizeAsync(new MessyAttributeRequest());

            var requirement = authorization.Captured.Should().ContainSingle().Subject;
            requirement.AllOfPermissions.Should().BeEquivalentTo("a:x", "b:x");
        }

        [Fact]
        public async Task TryAuthorizeAsync_WhenSystemInitiatedOnlyAndRunsInAWorker_ShouldSucceed()
        {
            var authorization = new CapturingAuthorizationService();
            var sut = CreateSut<SystemInitiatedRequest>(authorization);

            var result = await sut.TryAuthorizeAsync(new SystemInitiatedRequest());

            result.IsSuccess.Should().BeTrue();
            authorization.SystemInitiatedChecks.Should().Be(1);
            authorization.Captured.Should().BeEmpty();
        }

        [Fact]
        public async Task TryAuthorizeAsync_WhenSystemInitiatedOnlyAndNotInAWorker_ShouldBeRejected()
        {
            var authorization = new CapturingAuthorizationService
            {
                SystemInitiatedResult = Result.Forbidden("Access denied."),
            };
            var sut = CreateSut<SystemInitiatedRequest>(authorization);

            var result = await sut.TryAuthorizeAsync(new SystemInitiatedRequest());

            result.Status.Should().Be(ResultStatus.Forbidden);
            authorization.Captured.Should().BeEmpty();
        }

        [Fact]
        public async Task TryAuthorizeAsync_WhenSystemInitiatedAndAuthorizeAndRunsInAWorker_ShouldSkipUserAuthorization()
        {
            var authorization = new CapturingAuthorizationService();
            var sut = CreateSut<SystemOrAdminRequest>(authorization);

            var result = await sut.TryAuthorizeAsync(new SystemOrAdminRequest());

            result.IsSuccess.Should().BeTrue();
            authorization.SystemInitiatedChecks.Should().Be(1);
            authorization.Captured.Should().BeEmpty();
        }

        [Fact]
        public async Task TryAuthorizeAsync_WhenSystemInitiatedAndAuthorizeAndNotInAWorker_ShouldEvaluateAuthorize()
        {
            var authorization = new CapturingAuthorizationService
            {
                SystemInitiatedResult = Result.Forbidden("Access denied."),
                AuthorizeResult = Result.Forbidden("Access denied."),
            };
            var sut = CreateSut<SystemOrAdminRequest>(authorization);

            var result = await sut.TryAuthorizeAsync(new SystemOrAdminRequest());

            // The user path decides: here it denies, so the request is rejected.
            result.Status.Should().Be(ResultStatus.Forbidden);
            var requirement = authorization.Captured.Should().ContainSingle().Subject;
            requirement.AnyOfRoles.Should().BeEquivalentTo("Admin");
        }

        [Fact]
        public async Task TryAuthorizeAsync_WhenSystemInitiatedAndAuthorizeAndAuthorizeSucceeds_ShouldSucceed()
        {
            var authorization = new CapturingAuthorizationService
            {
                SystemInitiatedResult = Result.Forbidden("Access denied."),
            };
            var sut = CreateSut<SystemOrAdminRequest>(authorization);

            var result = await sut.TryAuthorizeAsync(new SystemOrAdminRequest());

            result.IsSuccess.Should().BeTrue();
            authorization.Captured.Should().ContainSingle();
        }

        [Fact]
        public async Task TryAuthorizeAsync_WhenUserInitiated_ShouldNotCheckTheExecutionOrigin()
        {
            var authorization = new CapturingAuthorizationService();
            var sut = CreateSut<SingleAttributeRequest>(authorization);

            await sut.TryAuthorizeAsync(new SingleAttributeRequest());

            authorization.SystemInitiatedChecks.Should().Be(0);
        }

        [Fact]
        public async Task TryAuthorizeAsync_WhenTheRequestAdministersAccess_ShouldCheckItAfterTheRequirements()
        {
            var authorization = new CapturingAuthorizationService();
            var sut = CreateSut<AdministrationRequest>(authorization);

            var result = await sut.TryAuthorizeAsync(new AdministrationRequest());

            result.IsSuccess.Should().BeTrue();
            authorization.Captured.Should().ContainSingle();
            authorization.AccessAdministrationChecks.Should().Be(1);
        }

        [Fact]
        public async Task TryAuthorizeAsync_WhenTheRequirementsFail_ShouldNotCheckTheAccessAdministration()
        {
            var authorization = new CapturingAuthorizationService
            {
                AuthorizeResult = Result.Forbidden("Access denied."),
            };
            var sut = CreateSut<AdministrationRequest>(authorization);

            var result = await sut.TryAuthorizeAsync(new AdministrationRequest());

            result.Status.Should().Be(ResultStatus.Forbidden);
            authorization.AccessAdministrationChecks.Should().Be(0);
        }

        [Fact]
        public async Task TryAuthorizeAsync_WhenTheAccessAdministrationIsDenied_ShouldReturnTheFailure()
        {
            var authorization = new CapturingAuthorizationService
            {
                AccessAdministrationResult = Result.Forbidden("Access denied."),
            };
            var sut = CreateSut<AdministrationRequest>(authorization);

            var result = await sut.TryAuthorizeAsync(new AdministrationRequest());

            result.Status.Should().Be(ResultStatus.Forbidden);
        }

        [Fact]
        public async Task TryAuthorizeAsync_WhenTheRequestDoesNotAdministerAccess_ShouldNotCheckIt()
        {
            var authorization = new CapturingAuthorizationService();
            var sut = CreateSut<SingleAttributeRequest>(authorization);

            await sut.TryAuthorizeAsync(new SingleAttributeRequest());

            authorization.AccessAdministrationChecks.Should().Be(0);
        }

        private static RequestAuthorizationService<TRequest> CreateSut<TRequest>(IAuthorizationService authorization)
            where TRequest : notnull
            => new(authorization, NullLogger<RequestAuthorizationService<TRequest>>.Instance);

        [Authorize(Roles = "Admin, Manager", Permissions = "a:x,b:x", Policies = "P1")]
        private sealed record SingleAttributeRequest;

        [Authorize(Roles = "Admin")]
        [Authorize(Roles = "Auditor")]
        private sealed record TwoAttributesRequest;

        [Authorize(Permissions = " a:x , ,b:x ,")]
        private sealed record MessyAttributeRequest;

        [SystemInitiated]
        private sealed record SystemInitiatedRequest;

        [SystemInitiated]
        [Authorize(Roles = "Admin")]
        private sealed record SystemOrAdminRequest;

        [Authorize(Roles = "Admin")]
        private sealed record AdministrationRequest : IAccessAdministrationRequest
        {
            public ScopeContext? TargetScope => null;

            public IReadOnlyCollection<string> RolesToGrant => [];

            public IReadOnlyCollection<string> PermissionsToGrant => [];
        }

        private sealed record NoAttributeRequest;

        private sealed class CapturingAuthorizationService : IAuthorizationService
        {
            public IReadOnlyCollection<AuthorizationRequirement> Captured { get; private set; } = [];

            public int SystemInitiatedChecks { get; private set; }

            public Result SystemInitiatedResult { get; init; } = Result.Success();

            public Result AuthorizeResult { get; init; } = Result.Success();

            public int AccessAdministrationChecks { get; private set; }

            public Result AccessAdministrationResult { get; init; } = Result.Success();

            public Task<Result> ValidateScopeAsync(Guid userId, ScopeContext scope, CancellationToken cancellationToken = default)
                => Task.FromResult(Result.Success());

            public Task<Result> AuthorizeAsync(
                IReadOnlyCollection<AuthorizationRequirement> requirements,
                Guid? resourceId,
                CancellationToken cancellationToken = default)
            {
                this.Captured = requirements;
                return Task.FromResult(this.AuthorizeResult);
            }

            public Task<Result> AuthorizeAccessAdministrationAsync(
                IAccessAdministrationRequest request,
                CancellationToken cancellationToken = default)
            {
                this.AccessAdministrationChecks++;
                return Task.FromResult(this.AccessAdministrationResult);
            }

            public Task<Result> AuthorizeSystemInitiatedAsync(CancellationToken cancellationToken = default)
            {
                this.SystemInitiatedChecks++;
                return Task.FromResult(this.SystemInitiatedResult);
            }
        }
    }
}
