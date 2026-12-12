#pragma warning disable CA1848, CA2254, CA1873, CA1822, IDE0060, CA2007
using Decisya.SharedKernel.Identity;
using Microsoft.Extensions.Logging;

namespace Decisya.ArchitectureTests.Fixtures.TenancyCompliant.PersonalDataLogs;

// Issue #401 green fixture (R-P21): a person id passed whole is masked by the log processor
// (PersonId.ToString() is always "***", and the type carries [Sensitive]), so the rule leaves it alone.

/// <summary>Logs a <c>PersonId</c> as itself.</summary>
public static class PersonIdLoggedWhole
{
    public static void Run(ILogger logger, PersonId person) => logger.LogInformation("Seen {Person}", person);
}
