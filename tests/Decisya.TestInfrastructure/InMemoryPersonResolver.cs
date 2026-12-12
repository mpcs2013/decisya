using Decisya.Modules.IdentityOps.Contracts;
using Decisya.SharedKernel.Identity;
using Decisya.SharedKernel.Tenancy;

namespace Decisya.TestInfrastructure;

/// <summary>
/// The in-memory <see cref="IPersonResolver"/> for Api test hosts whose <c>identity_ops</c> connection is a
/// placeholder (issue #401, G2 "Test hosts"; G3 S401-02). It makes no query and honours the contract it replaces:
/// it throws <see cref="InvalidOperationException"/> for a scope that is not a tenant resolution, mints one stable
/// person id per subject (<see cref="PersonResolutionStatus.Provisioned"/> on the first call,
/// <see cref="PersonResolutionStatus.Resolved"/> after), and returns <see cref="PersonResolutionStatus.Refused"/>
/// when a known subject arrives under another scope. It keys on <see cref="IdentitySubject"/> equality and never
/// reads <see cref="IdentitySubject.Value"/>.
/// </summary>
public sealed class InMemoryPersonResolver : IPersonResolver
{
    private readonly object _gate = new();
    private readonly Dictionary<IdentitySubject, (TenantId Scope, PersonId Person)> _links = [];

    public Task<PersonResolution> ResolveOrProvisionAsync(
        TenantResolution scope, IdentitySubject subject, CancellationToken cancellationToken)
    {
        if (scope.Kind != TenantResolutionKind.Tenant)
        {
            throw new InvalidOperationException("A person resolution needs a scope of kind Tenant.");
        }

        lock (_gate)
        {
            if (_links.TryGetValue(subject, out var link))
            {
                return Task.FromResult(link.Scope == scope.TenantId
                    ? new PersonResolution(PersonResolutionStatus.Resolved, link.Person)
                    : new PersonResolution(PersonResolutionStatus.Refused, default));
            }

            var person = PersonId.From(Guid.NewGuid());
            _links.Add(subject, (scope.TenantId, person));
            return Task.FromResult(new PersonResolution(PersonResolutionStatus.Provisioned, person));
        }
    }
}
