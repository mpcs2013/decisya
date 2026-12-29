namespace Decisya.Modules.Ledger.Contracts;

/// <summary><c>POST /api/ledger/category-starter-set/accept</c> (issue #462): the one value an accept carries.</summary>
/// <param name="Language">One of <see cref="StarterSetLanguages"/>, exact and ordinal.</param>
public sealed record AcceptStarterSetRequest(string Language);
