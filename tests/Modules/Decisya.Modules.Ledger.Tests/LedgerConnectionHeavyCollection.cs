namespace Decisya.Modules.Ledger.Tests;

/// <summary>
/// Issue #413: the test classes that warm up a pool or fire 16 to 40 requests at once share one Postgres container
/// (<c>max_connections</c> 300, <c>PostgresFixture</c> is an assembly fixture and keeps working inside a collection).
/// xUnit runs classes in parallel, so several of them at their peak at the same time exhausted the container (53300).
/// A collection with parallelization disabled runs its classes one after the other and not alongside any other class,
/// so at most one of them holds connections at a time.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class LedgerConnectionHeavyCollectionDefinition
{
    public const string Name = "Ledger tests that hold many connections at once";
}
