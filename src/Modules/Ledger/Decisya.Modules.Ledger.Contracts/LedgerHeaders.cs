namespace Decisya.Modules.Ledger.Contracts;

/// <summary>The delete's required confirmation of intent (issue #413, G1 Story 4). Not a security control: antiforgery is.</summary>
public static class LedgerHeaders
{
    /// <summary>The header name.</summary>
    public const string Confirm = "Decisya-Confirm";

    /// <summary>The one accepted value (exact, ordinal).</summary>
    public const string ConfirmDelete = "delete";
}
