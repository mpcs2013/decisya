using Decisya.Modules.Ledger.Contracts;
using Decisya.SharedKernel.Identity;

namespace Decisya.Modules.Ledger.Application;

/// <summary>
/// R-P22 (ADR-0028 decision 5 c): turns a stored person id into <c>you</c>, <c>member</c> or <c>formerMember</c>.
/// Equality only: Ledger never reads <c>PersonId.Value</c> (R-P24).
/// </summary>
internal static class ActorView
{
    public static string Of(PersonId actor, PersonId caller, IReadOnlySet<PersonId> members)
    {
        ArgumentNullException.ThrowIfNull(members);

        if (actor == caller)
        {
            return TransactionActors.You;
        }

        return members.Contains(actor) ? TransactionActors.Member : TransactionActors.FormerMember;
    }
}
