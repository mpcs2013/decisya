using Decisya.SharedKernel.Identity;

namespace Decisya.Modules.IdentityOps.Contracts;

/// <summary>
/// The result of resolving a caller's person. <paramref name="Person"/> is uninitialized when
/// <paramref name="Status"/> is <see cref="PersonResolutionStatus.Refused"/>.
/// </summary>
/// <param name="Status">The outcome.</param>
/// <param name="Person">The person id, or <c>default</c> for a refusal.</param>
public readonly record struct PersonResolution(PersonResolutionStatus Status, PersonId Person);
