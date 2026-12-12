using Microsoft.Extensions.Logging;

namespace Decisya.Modules.IdentityOps.Application;

/// <summary>
/// The compiled log messages the module writes (CA1848; Story 8). Every message is fixed text with no
/// parameter: no identity, tenant or person value is ever logged here. The request's enrichment scope
/// supplies the hashed user id and the trace id.
/// </summary>
internal static partial class IdentityOpsLog
{
    [LoggerMessage(EventId = 8000, Level = LogLevel.Information, Message = "IdentityOps: person provisioned on the first request of an identity.")]
    internal static partial void PersonProvisioned(ILogger logger);

    [LoggerMessage(EventId = 8001, Level = LogLevel.Warning, Message = "IdentityOps: person resolution refused, the identity is linked under another scope.")]
    internal static partial void PersonRefused(ILogger logger);
}
