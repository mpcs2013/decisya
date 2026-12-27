using Decisya.SharedKernel.Observability;

namespace Decisya.Modules.Ledger.Contracts;

/// <summary>Create or rename a category or a sub-category (issue #460).</summary>
/// <param name="Name">1 to 80 characters after trimming. Personal data: never logged.</param>
public sealed record CategoryNameRequest([property: Sensitive] string Name);
