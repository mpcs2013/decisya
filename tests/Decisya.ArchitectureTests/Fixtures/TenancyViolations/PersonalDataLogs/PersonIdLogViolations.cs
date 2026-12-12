#pragma warning disable CA1848, CA2254, CA1873, CA1822, IDE0060, CA2007
using Decisya.Modules.IdentityOps.Contracts;
using Decisya.SharedKernel.Identity;
using Microsoft.Extensions.Logging;

namespace Decisya.ArchitectureTests.Fixtures.TenancyViolations.PersonalDataLogs;

// Issue #401 red fixtures (R-P21, I-1a step; G1 Story 8): each method logs the value of a person id through one of
// its pinned readers, and each must be reported as a user identifier. None of them runs; the IL is what the rule
// reads. Synthetic only.

/// <summary>Logs <c>PersonId.ToCanonicalString()</c>.</summary>
public static class PersonIdCanonicalLogged
{
    public static void Run(ILogger logger, PersonId person) => logger.LogInformation("Seen {Person}", person.ToCanonicalString());
}

/// <summary>Logs <c>IdentitySubject.Value</c> (the identity service's sub).</summary>
public static class IdentitySubjectValueLogged
{
    public static void Run(ILogger logger, IdentitySubject subject) => logger.LogInformation("Seen {Subject}", subject.Value);
}

/// <summary>An audit-record look-alike whose actor is a raw <c>Guid</c> named <c>ActorPersonId</c> (#402, R-P21 I-1b step).</summary>
public sealed class ActorHolder
{
    public Guid ActorPersonId { get; init; }
}

/// <summary>Logs a <c>Guid</c> member named <c>ActorPersonId</c> (#402): reported by member name as a user identifier.</summary>
public static class ActorPersonIdGuidLogged
{
    public static void Run(ILogger logger, ActorHolder holder) => logger.LogInformation("Actor {Who}", holder.ActorPersonId);
}

/// <summary>Logs <c>PersonId.Value</c>.</summary>
public static class PersonIdValueLogged
{
    public static void Run(ILogger logger, PersonId person) => logger.LogInformation("Seen {Person}", person.Value);
}
