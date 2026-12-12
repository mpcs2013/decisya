using System.Text.Json;
using System.Text.Json.Serialization;

namespace Decisya.SharedKernel.Identity;

/// <summary>
/// Serializes <see cref="PersonId"/> as a plain JSON string in its canonical lower-case form, for the
/// internal paths that need it (messages and the audit trail, from #402 on). Internal, not public: only
/// <see cref="PersonId"/>'s own attribute names it, so no other assembly can put
/// <c>[JsonConverter(typeof(PersonIdJsonConverter))]</c> on a property (compile-time support for rule R-P12).
/// Every failure carries one fixed message that names no value.
/// </summary>
internal sealed class PersonIdJsonConverter : JsonConverter<PersonId>
{
    /// <summary>Raw tokens longer than this many UTF-8 bytes are rejected before they are read as a string.</summary>
    private const int MaxRawTokenLength = 128;

    private const string InvalidTokenMessage = "A person identifier must be a JSON string in the canonical GUID form.";

    private const string UninitializedMessage = "An uninitialized PersonId cannot be serialized.";

    public override PersonId Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.String)
        {
            throw new JsonException(InvalidTokenMessage);
        }

        var rawLength = reader.HasValueSequence ? reader.ValueSequence.Length : reader.ValueSpan.Length;
        if (rawLength > MaxRawTokenLength)
        {
            throw new JsonException(InvalidTokenMessage);
        }

        var text = reader.GetString();
        if (!PersonId.TryParse(text.AsSpan(), out var personId))
        {
            throw new JsonException(InvalidTokenMessage);
        }

        return personId;
    }

    public override void Write(Utf8JsonWriter writer, PersonId value, JsonSerializerOptions options)
    {
        if (!value.IsInitialized)
        {
            throw new JsonException(UninitializedMessage);
        }

        writer.WriteStringValue(value.ToCanonicalString());
    }
}
