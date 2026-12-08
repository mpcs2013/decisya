using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

namespace Decisya.ArchitectureTests;

/// <summary>
/// Issue #393, G3 M393-03 (d), T393-05: no foreign key in an EF model whose principal is the named entity (the ledger
/// <c>Account</c>) may have a delete behaviour other than <see cref="DeleteBehavior.Restrict"/> or
/// <see cref="DeleteBehavior.NoAction"/>. A cascading key would turn the "no transactions" delete into the EP-12 delete
/// without its step-up: deleting an account would silently delete its transactions. The rule holds vacuously today and
/// fails EP-04 at once if its transaction table adds <c>Cascade</c>, <c>SetNull</c>, <c>ClientCascade</c> or any other
/// variant. The principal is matched by the entity's CLR type name, because the ledger's entity is internal.
/// </summary>
public static class AccountCascadeRule
{
    public static IReadOnlyList<string> Violations(IModel model, string principalTypeName)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentException.ThrowIfNullOrWhiteSpace(principalTypeName);

        return model.GetEntityTypes()
            .SelectMany(entity => entity.GetForeignKeys())
            .Where(key => string.Equals(key.PrincipalEntityType.ClrType.Name, principalTypeName, StringComparison.Ordinal))
            .Where(key => key.DeleteBehavior is not (DeleteBehavior.Restrict or DeleteBehavior.NoAction))
            .Select(key => $"{key.DeclaringEntityType.ClrType.Name} references {principalTypeName} with {key.DeleteBehavior}")
            .ToList();
    }
}
