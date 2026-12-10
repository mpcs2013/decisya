namespace Decisya.Modules.IdentityOps.Tests.TestSupport;

/// <summary>
/// Tests that read the process-wide IdentityOps counters or alter a cluster-wide Postgres role (the outage and
/// recovery case, NFR-97) run alone: a <c>MeterListener</c> sees every resolver in the process, and a role that
/// goes <c>NOLOGIN</c> with its backends terminated must not disturb a parallel test. Others run in parallel.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class SerialTestGroup
{
    public const string Name = "IdentityOps tests that read counters or alter a role";
}
