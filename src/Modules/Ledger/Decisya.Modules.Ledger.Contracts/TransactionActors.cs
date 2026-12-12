namespace Decisya.Modules.Ledger.Contracts;

/// <summary>The only wire values of <c>createdBy</c> and <c>lastEditedBy</c> (ADR-0028 decision 5 c, rule R-P22).</summary>
public static class TransactionActors
{
    /// <summary>The caller.</summary>
    public const string You = "you";

    /// <summary>Another current member of the space.</summary>
    public const string Member = "member";

    /// <summary>A person who is no longer a member of the space.</summary>
    public const string FormerMember = "formerMember";
}
