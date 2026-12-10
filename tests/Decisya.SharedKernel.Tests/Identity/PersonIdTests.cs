using System.Reflection;
using System.Text.Json;
using Decisya.SharedKernel.Identity;
using Decisya.SharedKernel.Observability;

namespace Decisya.SharedKernel.Tests.Identity;

/// <summary>
/// Issue #401, G1 Story 1 (scenarios 3 and 4) and Story 4 (scenarios 1 and 5), G2 rule R-P04: the person id type
/// (random version 4, never rendered, canonical text only, never bound), its JSON converter (fixed messages that
/// repeat no input) and the HTTP-refusing converter (every path throws and names no value).
/// </summary>
[Trait("Category", "Unit")]
public class PersonIdTests
{
    private const string RefusalMessage = "A PersonId is never read from or written to an HTTP body.";

    private sealed class HoldsPerson
    {
        public PersonId Person { get; set; }
    }

    private static JsonSerializerOptions RefusingOptions()
    {
        var options = new JsonSerializerOptions();
        options.Converters.Add(new PersonIdRefusingJsonConverter());
        return options;
    }

    [Fact]
    public void The_person_id_is_random_and_not_derived()
    {
        var seen = new HashSet<Guid>();
        for (var i = 0; i < 1000; i++)
        {
            var person = PersonId.New();

            person.IsInitialized.Should().BeTrue();
            person.Value.Should().NotBe(Guid.Empty);
            person.Value.Version.Should().Be(4);
            seen.Add(person.Value).Should().BeTrue("no two minted person ids are equal");
        }
    }

    [Fact]
    public void ToString_returns_three_stars_for_an_initialized_and_a_default_value()
    {
        PersonId.New().ToString().Should().Be("***");
        default(PersonId).ToString().Should().Be("***");
    }

    [Fact]
    public void A_default_value_is_uninitialized_and_refuses_its_readers()
    {
        var person = default(PersonId);

        person.IsInitialized.Should().BeFalse();
        var value = () => person.Value;
        var text = () => person.ToCanonicalString();
        value.Should().Throw<InvalidOperationException>();
        text.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void From_refuses_the_empty_guid_with_a_fixed_message_that_names_no_value()
    {
        var act = () => PersonId.From(Guid.Empty);

        act.Should().Throw<PersonIdFormatException>();
    }

    [Theory]
    [InlineData("018F2C9E-6B7A-4C3E-8B1A-2F3C4D5E6F70")]
    [InlineData("{8f2c9e6b-7a4c-4c3e-8b1a-2f3c4d5e6f70}")]
    [InlineData(" 8f2c9e6b-7a4c-4c3e-8b1a-2f3c4d5e6f70")]
    [InlineData("8f2c9e6b-7a4c-4c3e-8b1a-2f3c4d5e6f70 ")]
    [InlineData("00000000-0000-0000-0000-000000000000")]
    [InlineData("8f2c9e6b-7a4c-4c3e-8b1a-2f3c4d5e6f7")]
    [InlineData("8f2c9e6b-7a4c-4c3e-8b1a-2f3c4d5e6f700")]
    [InlineData("0x8f2c9e6b7a4c4c3e8b1a2f3c4d5e6f70")]
    [InlineData("8f2c9e6b7a4c4c3e8b1a2f3c4d5e6f70")]
    [InlineData("")]
    public void TryParse_refuses_every_non_canonical_form(string text)
    {
        PersonId.TryParse(text.AsSpan(), out var person).Should().BeFalse();
        person.IsInitialized.Should().BeFalse();
    }

    [Fact]
    public void TryParse_accepts_the_canonical_lower_case_form_and_round_trips()
    {
        var minted = PersonId.New();

        PersonId.TryParse(minted.ToCanonicalString().AsSpan(), out var parsed).Should().BeTrue();

        parsed.Should().Be(minted);
        (parsed == minted).Should().BeTrue();
        parsed.GetHashCode().Should().Be(minted.GetHashCode());
    }

    [Fact]
    public void PersonId_has_no_string_TryParse_overload_and_is_not_IParsable_so_it_is_never_model_bound()
    {
        var overloads = typeof(PersonId).GetMethods(BindingFlags.Public | BindingFlags.Static)
            .Where(m => m.Name == "TryParse")
            .ToList();

        overloads.Should().ContainSingle("only the ReadOnlySpan<char> overload exists");
        overloads.Single().GetParameters()[0].ParameterType.Should().Be(typeof(ReadOnlySpan<char>));
        typeof(PersonId).GetInterfaces().Select(i => i.Name).Should().NotContain(name => name.StartsWith("IParsable", StringComparison.Ordinal));
        typeof(PersonId).GetMethods(BindingFlags.Public | BindingFlags.Static).Should().NotContain(m => m.Name == "Parse");
    }

    [Fact]
    public void PersonId_is_marked_Sensitive()
    {
        typeof(PersonId).GetCustomAttribute<SensitiveAttribute>().Should().NotBeNull();
    }

    [Fact]
    public void Serializing_writes_the_canonical_string_and_reading_it_back_gives_the_same_person()
    {
        var person = PersonId.New();

        var json = JsonSerializer.Serialize(new HoldsPerson { Person = person });
        var back = JsonSerializer.Deserialize<HoldsPerson>(json)!;

        json.Should().Contain(person.ToCanonicalString());
        back.Person.Should().Be(person);
    }

    [Theory]
    [InlineData("\"NOT-A-GUID-MARKER-9f3a\"")]
    [InlineData("\"018F2C9E-6B7A-4C3E-8B1A-2F3C4D5E6F70\"")]
    [InlineData("\"\"")]
    [InlineData("123")]
    [InlineData("null")]
    [InlineData("{}")]
    public void The_converter_throws_JsonException_with_a_fixed_message_that_repeats_no_input(string json)
    {
        var act = () => JsonSerializer.Deserialize<HoldsPerson>("{\"Person\":" + json + "}");

        var failure = act.Should().Throw<JsonException>().Which;
        failure.Message.Should().NotContain("MARKER-9f3a").And.NotContain("018F2C9E");
    }

    [Fact]
    public void The_converter_refuses_a_raw_token_over_128_bytes()
    {
        var json = "{\"Person\":\"" + new string('a', 200) + "\"}";

        var act = () => JsonSerializer.Deserialize<HoldsPerson>(json);

        act.Should().Throw<JsonException>();
    }

    [Fact]
    public void The_converter_refuses_to_write_an_uninitialized_value()
    {
        var act = () => JsonSerializer.Serialize(new HoldsPerson());

        act.Should().Throw<JsonException>();
    }

    [Fact]
    public void The_refusing_converter_throws_on_write_read_nullable_array_and_dictionary_key_and_names_no_value()
    {
        var options = RefusingOptions();
        var person = PersonId.New();
        var canonical = person.ToCanonicalString();

        var paths = new Dictionary<string, Action>
        {
            ["write"] = () => JsonSerializer.Serialize(new HoldsPerson { Person = person }, options),
            ["write nullable"] = () => JsonSerializer.Serialize<PersonId?>(person, options),
            ["write array"] = () => JsonSerializer.Serialize(new[] { person }, options),
            ["write dictionary key"] = () => JsonSerializer.Serialize(new Dictionary<PersonId, int> { [person] = 1 }, options),
            ["read"] = () => JsonSerializer.Deserialize<HoldsPerson>("{\"Person\":\"" + canonical + "\"}", options),
            ["read dictionary key"] = () => JsonSerializer.Deserialize<Dictionary<PersonId, int>>("{\"" + canonical + "\":1}", options),
        };

        foreach (var (path, act) in paths)
        {
            var failure = act.Should().Throw<InvalidOperationException>(path).Which;
            failure.Message.Should().Be(RefusalMessage, path);
            failure.Message.Should().NotContain(canonical, path);
        }
    }
}
