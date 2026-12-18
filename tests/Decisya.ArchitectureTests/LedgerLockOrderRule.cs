using Mono.Cecil;

namespace Decisya.ArchitectureTests;

/// <summary>
/// Issue #413, G2 R-413-2 (Q-3 C), the ordering half: a Ledger handler that writes an existing account takes the account
/// row lock (<c>AccountLock.TakeAsync</c> or <c>TakeInOrderAsync</c>) before anything else in the same method purges,
/// saves, appends an audit record or runs the balance guard, and it purges the account's expired deletions
/// (<c>ExpiredTransactionPurge.RunAsync</c>) after the lock. The scan is the repository's IL model
/// (<see cref="CompilerGeneratedTypeWalk"/>, <see cref="IlScan"/>): the references of one method, an async state machine's
/// <c>MoveNext</c> included, in instruction order, which follows source order. A method that purges, saves or appends
/// without taking the lock itself is reported too, so a write cannot move into a helper that never locks.
/// </summary>
internal static class LedgerLockOrderRule
{
    public const string AccountLockType = "Decisya.Modules.Ledger.Application.AccountLock";

    public const string PurgeType = "Decisya.Modules.Ledger.Application.ExpiredTransactionPurge";

    private static readonly HashSet<string> LockMembers = ["TakeAsync", "TakeInOrderAsync"];

    private static readonly HashSet<string> GuardedMembers = ["SaveChangesAsync", "AppendAsync", "AllowsAsync"];

    /// <summary>One line per violation over the handler types named in <paramref name="handlerTypes"/> (reflection-style full names).</summary>
    public static IReadOnlyList<string> Violations(AssemblyDefinition assembly, IReadOnlySet<string> handlerTypes)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        ArgumentNullException.ThrowIfNull(handlerTypes);

        var violations = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (var type in assembly.MainModule.GetTypes().Where(t => !CompilerGeneratedTypeWalk.IsCompilerGenerated(t)))
        {
            var typeName = MethodReferenceScan.ReflectionName(type);
            if (!handlerTypes.Contains(typeName))
            {
                continue;
            }

            seen.Add(typeName);
            var takesLock = false;
            var purges = false;

            foreach (var (_, method) in CompilerGeneratedTypeWalk.MethodsIncludingCompilerGeneratedDescendants(type))
            {
                if (!method.HasBody)
                {
                    continue;
                }

                var references = ReferencesInOrder(method);
                var firstLock = references.FindIndex(IsLock);

                if (firstLock < 0)
                {
                    if (references.Exists(IsGuarded))
                    {
                        violations.Add($"{typeName}.{method.Name} purges, saves, appends or runs the balance guard without taking the account lock in the same method");
                    }

                    continue;
                }

                takesLock = true;
                purges |= references.Exists(IsPurge);

                foreach (var early in references.Take(firstLock).Where(IsGuarded))
                {
                    violations.Add($"{typeName}.{method.Name} references {early.Member} before it takes the account lock");
                }
            }

            if (!takesLock)
            {
                violations.Add($"{typeName} never takes the account lock");
            }
            else if (!purges)
            {
                violations.Add($"{typeName} never purges the account's expired deletions after the lock");
            }
        }

        violations.AddRange(handlerTypes.Where(name => !seen.Contains(name)).Order(StringComparer.Ordinal).Select(name => $"{name} was not found (moved, renamed or removed)"));
        return violations;
    }

    private static List<(string Declaring, string Member)> ReferencesInOrder(MethodDefinition method)
    {
        var references = new List<(string Declaring, string Member)>();
        foreach (var instruction in method.Body.Instructions)
        {
            if (IlScan.TryMemberOperand(instruction.Operand, out var declaring, out var member))
            {
                references.Add((IlScan.ElementOf(declaring).FullName, member));
            }
        }

        return references;
    }

    private static bool IsLock((string Declaring, string Member) reference) =>
        reference.Declaring == AccountLockType && LockMembers.Contains(reference.Member);

    private static bool IsPurge((string Declaring, string Member) reference) =>
        reference.Declaring == PurgeType && reference.Member == "RunAsync";

    private static bool IsGuarded((string Declaring, string Member) reference) =>
        IsPurge(reference) || GuardedMembers.Contains(reference.Member);
}
