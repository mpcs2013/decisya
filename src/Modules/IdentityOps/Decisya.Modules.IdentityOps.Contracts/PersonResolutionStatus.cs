namespace Decisya.Modules.IdentityOps.Contracts;

/// <summary>
/// The outcome of <see cref="IPersonResolver.ResolveOrProvisionAsync"/>. There is no zero value, so a
/// default never reads as an outcome, and a value is never renumbered.
/// </summary>
public enum PersonResolutionStatus
{
    /// <summary>The identity already had a link under the scope.</summary>
    Resolved = 1,

    /// <summary>This call minted the person id and wrote the link.</summary>
    Provisioned = 2,

    /// <summary>The identity is linked under another scope, or the race left no readable link. Generic 403.</summary>
    Refused = 3,
}
