using Mono.Cecil;

namespace Decisya.ArchitectureTests;

/// <summary>One member a rule pins the readers of: the declaring type's Cecil full name and the member name (a getter is <c>get_X</c>).</summary>
internal sealed record MemberTarget(string DeclaringType, string Member);

/// <summary>
/// Issue #401, the shared reader rule behind R-P01, R-P02, R-P11 (platform scope), R-P23 and R-P24: which types
/// reference a pinned member. The scan is the repository's own IL model (<see cref="IlScan"/>,
/// <see cref="CompilerGeneratedTypeWalk"/>): call, callvirt, newobj, ldftn, ldtoken and field operands count, and a
/// reference inside a compiler-generated closure, async state machine or expression tree is credited to the
/// declaring type. A reader is identified by its assembly and its reflection-style full name, so a same-named type in
/// another assembly is never exempt.
/// </summary>
internal static class MemberReaderRule
{
    /// <summary>The "assembly:type" key of an allow-list entry.</summary>
    public static string Key(string assemblyName, string typeFullName) => $"{assemblyName}:{typeFullName}";

    /// <summary>Every type (as <see cref="Key"/>) that references at least one of the targets.</summary>
    public static IReadOnlySet<string> ReadersOf(
        IEnumerable<AssemblyDefinition> assemblies, IReadOnlyCollection<MemberTarget> targets, Func<string, string, bool>? inScope = null)
    {
        ArgumentNullException.ThrowIfNull(assemblies);
        ArgumentNullException.ThrowIfNull(targets);

        var readers = new HashSet<string>(StringComparer.Ordinal);
        foreach (var assembly in assemblies)
        {
            foreach (var (key, _) in References(assembly, targets, inScope))
            {
                readers.Add(key);
            }
        }

        return readers;
    }

    /// <summary>One line per reader that is not in <paramref name="allowed"/>, naming the type and the member.</summary>
    public static IReadOnlyList<string> Evaluate(
        IEnumerable<AssemblyDefinition> assemblies,
        IReadOnlyCollection<MemberTarget> targets,
        IReadOnlySet<string> allowed,
        Func<string, string, bool>? inScope = null)
    {
        ArgumentNullException.ThrowIfNull(assemblies);
        ArgumentNullException.ThrowIfNull(targets);
        ArgumentNullException.ThrowIfNull(allowed);

        var failures = new List<string>();
        foreach (var assembly in assemblies)
        {
            foreach (var (key, member) in References(assembly, targets, inScope))
            {
                if (!allowed.Contains(key))
                {
                    failures.Add($"{key} references {member}");
                }
            }
        }

        return [.. failures.Distinct(StringComparer.Ordinal)];
    }

    /// <summary>Reads every assembly of <paramref name="paths"/>, runs <paramref name="evaluate"/> over them and closes them.</summary>
    public static T OverPaths<T>(IEnumerable<string> paths, Func<IReadOnlyList<AssemblyDefinition>, T> evaluate)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(evaluate);

        var opened = new List<AssemblyDefinition>();
        try
        {
            foreach (var path in paths)
            {
                opened.Add(AssemblyDefinition.ReadAssembly(path));
            }

            return evaluate(opened);
        }
        finally
        {
            foreach (var assembly in opened)
            {
                assembly.Dispose();
            }
        }
    }

    private static IEnumerable<(string Key, string Member)> References(
        AssemblyDefinition assembly, IReadOnlyCollection<MemberTarget> targets, Func<string, string, bool>? inScope)
    {
        var assemblyName = assembly.Name.Name;

        foreach (var type in assembly.MainModule.GetTypes().Where(t => !CompilerGeneratedTypeWalk.IsCompilerGenerated(t)))
        {
            var typeName = MethodReferenceScan.ReflectionName(type);
            if (inScope is not null && !inScope(assemblyName, typeName))
            {
                continue;
            }

            var key = Key(assemblyName, typeName);

            foreach (var (_, method) in CompilerGeneratedTypeWalk.MethodsIncludingCompilerGeneratedDescendants(type))
            {
                if (!method.HasBody)
                {
                    continue;
                }

                foreach (var instruction in method.Body.Instructions)
                {
                    if (!IlScan.TryMemberOperand(instruction.Operand, out var declaring, out var member))
                    {
                        continue;
                    }

                    var declaringName = IlScan.ElementOf(declaring).FullName;
                    if (targets.Any(t => string.Equals(t.DeclaringType, declaringName, StringComparison.Ordinal)
                        && string.Equals(t.Member, member, StringComparison.Ordinal)))
                    {
                        yield return (key, $"{declaringName}.{member}");
                    }
                }
            }
        }
    }
}
