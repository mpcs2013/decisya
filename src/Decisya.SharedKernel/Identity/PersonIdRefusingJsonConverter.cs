using System.Text.Json;
using System.Text.Json.Serialization;

namespace Decisya.SharedKernel.Identity;

/// <summary>
/// Registered on every HTTP serializer options instance (ADR-0028 decision 1; rule R-P12): a
/// <see cref="PersonId"/> never crosses the HTTP boundary, in either direction, as a value, a property
/// name, a nullable, an array element or a dictionary key. Every path throws
/// <see cref="InvalidOperationException"/> with one fixed message that names no value. A thrown refusal is
/// a programming error: it surfaces as the generic 500, never as a client message.
/// </summary>
public sealed class PersonIdRefusingJsonConverter : JsonConverter<PersonId>
{
    private const string RefusalMessage = "A PersonId is never read from or written to an HTTP body.";

    public override PersonId Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        throw new InvalidOperationException(RefusalMessage);

    public override void Write(Utf8JsonWriter writer, PersonId value, JsonSerializerOptions options) =>
        throw new InvalidOperationException(RefusalMessage);

    public override PersonId ReadAsPropertyName(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        throw new InvalidOperationException(RefusalMessage);

    public override void WriteAsPropertyName(Utf8JsonWriter writer, PersonId value, JsonSerializerOptions options) =>
        throw new InvalidOperationException(RefusalMessage);
}
