using Decisya.SharedKernel.Identity;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Decisya.Infrastructure.Persistence;

/// <summary>
/// Converts <see cref="PersonId"/> to and from the <c>uuid</c> column type (ADR-0028). Writing an
/// uninitialized value throws (<see cref="PersonId.Value"/> already does); reading <see cref="Guid.Empty"/>
/// throws <see cref="PersonIdFormatException"/>, so an empty stored value never silently becomes
/// <c>default(PersonId)</c>. A module registers it for its own context; it is a pinned reader of the value
/// (rule R-P24).
/// </summary>
public sealed class PersonIdValueConverter() : ValueConverter<PersonId, Guid>(
    id => id.Value,
    value => PersonId.From(value));
