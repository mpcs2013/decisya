using Decisya.SharedKernel.Identity;
using Decisya.SharedKernel.Tenancy;

namespace Decisya.TestInfrastructure;

/// <summary>
/// A settable <see cref="ICurrentCaller"/> for tests (issue #24, person id since #402). Like the production
/// caller it throws <see cref="InvalidOperationException"/> when no person is set, so a test that forgets
/// one gets the fail-closed "no resolved person" behaviour, never a placeholder.
/// </summary>
public sealed class TestCurrentCaller : ICurrentCaller
{
    /// <summary>
    /// A fixed identity-service subject some scenarios use as the admin's <c>sub</c> claim (never a person id;
    /// the caller itself carries only <see cref="DefaultPerson"/>).
    /// </summary>
    public const string DefaultUserId = "3f2d1c9a-8b7e-4d6c-a5f4-0e1d2c3b4a59";

    /// <summary>The default person the scenarios use.</summary>
    public static readonly PersonId DefaultPerson = PersonId.From(new Guid("7a1e5c3b-2d4f-4b6a-9c8d-1e0f2a3b4c5d"));

    /// <summary>The caller's person; <see langword="null"/> means "no resolved person".</summary>
    public PersonId? Person { get; set; } = DefaultPerson;

    /// <summary>Whether the caller is a tenant-less platform admin (issue #25). Defaults to <see langword="false"/>, like every caller that carries no role information.</summary>
    public bool IsPlatformAdmin { get; set; }

    public PersonId PersonId => Person ?? throw new InvalidOperationException("No resolved person (test stub).");
}
