using Decisya.SharedKernel.Observability;

namespace Decisya.Modules.Ledger.Contracts;

/// <summary>A sub-category (issue #460).</summary>
/// <param name="Id">The sub-category's id.</param>
/// <param name="CategoryId">Its category.</param>
/// <param name="Name">As typed after trimming. Personal data: never logged.</param>
/// <param name="TransactionCount">The live transactions holding this sub-category.</param>
public sealed record SubcategoryDto(Guid Id, Guid CategoryId, [property: Sensitive] string Name, int TransactionCount);
