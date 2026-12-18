using Decisya.ServiceDefaults.Logging;
using Decisya.SharedKernel.Identity;

namespace Decisya.ServiceDefaults.Tests.Logging;

/// <summary>Story 4 scenario 3 and NFR-11: user_id is a one-way, keyed hash, never the raw id.</summary>
public class UserIdHasherTests
{
    [Fact]
    public void Is_deterministic_for_a_fixed_key()
    {
        var hasher = new UserIdHasher(Convert.FromBase64String(Canaries.HashKey()));

        hasher.Hash("user-42").Should().Be(hasher.Hash("user-42"));
    }

    [Fact]
    public void Differs_across_keys()
    {
        var userId = "user-42";
        var first = new UserIdHasher(Convert.FromBase64String(Canaries.HashKey()));
        var second = new UserIdHasher(Convert.FromBase64String(Canaries.HashKey()));

        first.Hash(userId).Should().NotBe(second.Hash(userId));
    }

    [Fact]
    public void Output_never_contains_the_input()
    {
        var userId = Canaries.Unique("user-id");
        var hasher = new UserIdHasher(Convert.FromBase64String(Canaries.HashKey()));

        var hash = hasher.Hash(userId);

        hash.Should().NotContain(userId);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void Empty_or_null_input_hashes_to_null(string? userId)
    {
        var hasher = new UserIdHasher(Convert.FromBase64String(Canaries.HashKey()));

        hasher.Hash(userId).Should().BeNull();
    }

    // ---- #402 (R-P14): the person-id form ----

    private static readonly PersonId Person = PersonId.From(new Guid("5b2f8c1e-9a4d-4e7b-8c3a-6d1f0e2b9a47"));

    [Fact]
    public void HashPerson_is_null_for_null_and_throws_for_an_uninitialized_person()
    {
        var hasher = new UserIdHasher(Convert.FromBase64String(Canaries.HashKey()));

        hasher.HashPerson(null).Should().BeNull();
        var act = () => hasher.HashPerson(default(PersonId));
        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void HashPerson_is_deterministic_32_lowercase_hex_and_never_contains_the_input()
    {
        var hasher = new UserIdHasher(Convert.FromBase64String(Canaries.HashKey()));

        var hash = hasher.HashPerson(Person);

        hash.Should().Be(hasher.HashPerson(Person)).And.MatchRegex("^[0-9a-f]{32}$");
        hash.Should().NotContain(Person.ToCanonicalString());
    }

    [Fact]
    public void HashPerson_uses_the_person_label_so_it_differs_from_Hash_of_the_same_text()
    {
        var hasher = new UserIdHasher(Convert.FromBase64String(Canaries.HashKey()));

        hasher.HashPerson(Person).Should().NotBe(hasher.Hash(Person.ToCanonicalString()));
    }

    [Fact]
    public void HashPerson_is_the_HMAC_of_the_person_label_and_the_canonical_text_under_the_key()
    {
        var key = Convert.FromBase64String(Canaries.HashKey());
        var hasher = new UserIdHasher(key);
        var mac = System.Security.Cryptography.HMACSHA256.HashData(
            key, System.Text.Encoding.UTF8.GetBytes("decisya.person_id.v1\0" + Person.ToCanonicalString()));

        hasher.HashPerson(Person).Should().Be(Convert.ToHexStringLower(mac.AsSpan(0, 16)));
    }

    [Fact]
    public void Output_is_32_lowercase_hex_characters()
    {
        var hasher = new UserIdHasher(Convert.FromBase64String(Canaries.HashKey()));

        var hash = hasher.Hash("user-42");

        hash.Should().MatchRegex("^[0-9a-f]{32}$");
    }
}
