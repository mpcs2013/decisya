using Mono.Cecil;
using Mono.Cecil.Cil;

namespace Decisya.ArchitectureTests;

/// <summary>
/// Issue #401: an in-memory assembly with one static class whose one method names the given members (a
/// <c>ldtoken</c> each, which the repository's IL scan counts like a call). It is the red fixture of the member
/// reader rules: the reference to a pinned member is real (imported from the real runtime member), and no project
/// reference or lock-file entry is needed for the type that holds it. Never loaded or run; Cecil only reads it back.
/// </summary>
internal static class SyntheticAssembly
{
    public static AssemblyDefinition Referencing(string assemblyName, string typeFullName, params System.Reflection.MethodBase[] members)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(assemblyName);
        ArgumentException.ThrowIfNullOrWhiteSpace(typeFullName);
        ArgumentNullException.ThrowIfNull(members);

        var assembly = AssemblyDefinition.CreateAssembly(
            new AssemblyNameDefinition(assemblyName, new Version(1, 0, 0, 0)), assemblyName, ModuleKind.Dll);
        var module = assembly.MainModule;

        var lastDot = typeFullName.LastIndexOf('.');
        var type = new TypeDefinition(
            typeFullName[..lastDot],
            typeFullName[(lastDot + 1)..],
            TypeAttributes.Public | TypeAttributes.Abstract | TypeAttributes.Sealed,
            module.TypeSystem.Object);
        module.Types.Add(type);

        var method = new MethodDefinition("Run", MethodAttributes.Public | MethodAttributes.Static, module.TypeSystem.Void);
        type.Methods.Add(method);

        var il = method.Body.GetILProcessor();
        foreach (var member in members)
        {
            il.Emit(OpCodes.Ldtoken, module.ImportReference(member));
            il.Emit(OpCodes.Pop);
        }

        il.Emit(OpCodes.Ret);
        return assembly;
    }
}
