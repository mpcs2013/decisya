#pragma warning disable CA1848, CA2254, CA1873, CA1822, IDE0060, CA2007
using Decisya.SharedKernel.Identity;
using Microsoft.Extensions.Logging;

namespace Decisya.ArchitectureTests.Fixtures.TenancyViolations.PersonalDataLogs;

// Issue #401 red fixtures (R-P21, I-1a step; G1 Story 8): each method logs the value of a person id through one of
// its pinned readers, and each must be reported as a user identifier. None of them runs; the IL is what the rule
// reads. Synthetic only. The IdentitySubject.Value case has no fixture here: this project does not reference
// Decisya.Modules.IdentityOps.Contracts (a lock-file change for the main session; see the G5 record).

/// <summary>Logs <c>PersonId.ToCanonicalString()</c>.</summary>
public static class PersonIdCanonicalLogged
{
    public static void Run(ILogger logger, PersonId person) => logger.LogInformation("Seen {Person}", person.ToCanonicalString());
}

/// <summary>Logs <c>PersonId.Value</c>.</summary>
public static class PersonIdValueLogged
{
    public static void Run(ILogger logger, PersonId person) => logger.LogInformation("Seen {Person}", person.Value);
}
