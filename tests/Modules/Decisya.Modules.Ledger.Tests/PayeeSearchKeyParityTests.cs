using System.Globalization;
using System.Text;
using Decisya.Modules.Ledger.Domain;
using Decisya.Modules.Ledger.Tests.TestSupport;
using Decisya.TestInfrastructure;
using Npgsql;
using static Decisya.Modules.Ledger.Tests.TestSupport.TransactionHarness;

namespace Decisya.Modules.Ledger.Tests;

/// <summary>
/// Issue #478, G2 R-478-2 (G3 M478-03 (c), T478-08): the .NET payee fold equals the generated <c>payees.search_key</c>
/// column of a real Postgres. A difference is a finding to report, never a code point to leave out.
/// </summary>
[Trait("Category", "Integration")]
public sealed class PayeeSearchKeyParityTests(PostgresFixture pg)
{
    // Every stored name and typed text of G1 Stories 1 to 3; each is compared in NFC and in NFD.
    private static readonly string[] Scenarios =
    [
        "Caf\u00E9 Noord", "Cafe Noord", "cafe", "caf\u00E9", "CAF\u00C9", "Jo\u00E3o Silva", "joao", "P\u00E3o de L\u00F3", "de lo",
        "Caff\u00E8 L\u00EC", "fe li", "Tr\u00EAs Irm\u00E3os", "TRES", "M\u00FCller", "mull", "\u0130kea", "ikea",
        "S\u00F8rensen", "S\u00D8RENSEN", "soren", "Sorensen", "s\u00F8ren", "\u0141ukasz", "lukasz", "\u0141\u00F3d\u017A", "lodz",
        "\u0110or\u0111e", "dorde", "Stra\u00DFe Caf\u00E9", "strasse", "Strasse", "stra\u00DFe", "STRA\u1E9EE", "Stra\u00DFe", "stras",
        "\u00C6bler", "aebler", "Aebler", "\u00E6bler", "B\u0153uf", "boeuf", "Boeuf", "B\u0152UF", "\u01FErsted", "orsted",
        "\u00DE\u00F3r", "thor", "\u304C\u3093\u3053", "\u304B\u3093\u3053", "cafe noord", "B\u00E9", "be",
        "100% Caf\u00E9", "1000 Caf\u00E9", "100%", "A_\u00E9 Shop", "AXe Shop", "a_e", "L'\u00C9t\u00E9", "LEte", "l'ete",
        "Caf\u00E9 S\u00F8ren", "Cafe Soren", "cafe soren", "caf\u00E9 s\u00F8ren", "Jo\u00E3o", "C\u00E0n\u00E0ry-\u00D1ame-\u00D8\u00DF",
        "\u00C2ngela", "angela", "S\u00F8ren Stra\u00DFe", "soren strasse",
    ];

    private static readonly string[] ListLetters =
    [
        "\u00F8", "\u00D8", "\u0142", "\u0141", "\u0111", "\u0110", "\u00DF", "\u1E9E", "\u00E6", "\u00C6", "\u0153", "\u0152",
    ];

    private static string Hex(string text) =>
        string.Join(" ", text.Select(c => ((int)c).ToString("X4", CultureInfo.InvariantCulture)));

    /// <summary>Inserts the names in one statement and returns what the database stored as each one's key.</summary>
    private static async Task<Dictionary<string, string>> StoredKeysAsync(LedgerHarness h, string[] names, CancellationToken ct)
    {
        var keys = new Dictionary<string, string>(StringComparer.Ordinal);
        await using var connection = new NpgsqlConnection(h.OwnerConnectionString);
        await connection.OpenAsync(ct);
        await using var command = new NpgsqlCommand(
            "INSERT INTO ledger.payees (id, tenant_id, name, created_at) " +
            "SELECT gen_random_uuid(), gen_random_uuid(), n, now() FROM unnest(@names) AS n RETURNING name, search_key",
            connection);
        command.Parameters.Add(new NpgsqlParameter<string[]>("names", names));
        await using var reader = await command.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            keys.Add(reader.GetString(0), reader.GetString(1));
        }

        return keys;
    }

    private async Task AssertParityAsync(IEnumerable<string> names, Func<string, string> server)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        string[] distinct = [.. names.Distinct(StringComparer.Ordinal)];

        var stored = await StoredKeysAsync(h, distinct, ct);

        stored.Should().HaveCount(distinct.Length, "every name comes back exactly as inserted");
        var differences = distinct
            .Where(name => !string.Equals(server(name), stored[name], StringComparison.Ordinal))
            .Select(name => $"name [{Hex(name)}]: server [{Hex(server(name))}], database [{Hex(stored[name])}]")
            .ToList();
        differences.Take(40).Should().BeEmpty("the two folds are one function; differences in all: {0}", differences.Count);
    }

    private static string FilterKey(string typed)
    {
        PayeeSearchText.TryCreate(typed, out var search).Should().BeTrue(Hex(typed));
        return search!.Value.Key;
    }

    [Fact]
    public Task The_filter_key_equals_the_stored_search_key_for_every_scenario_text_in_NFC_and_NFD() =>
        AssertParityAsync(
            Scenarios.SelectMany(s => new[] { s.Normalize(NormalizationForm.FormC), s.Normalize(NormalizationForm.FormD) }),
            FilterKey);

    [Fact]
    public Task The_filter_key_equals_the_stored_search_key_for_every_dropped_mark_and_listed_letter()
    {
        var marks = Enumerable.Range(0x0300, 0x036F - 0x0300 + 1).Select(c => "a" + (char)c);
        var letters = ListLetters.SelectMany(l => new[] { l, $"x{l}y {l}{l}" });
        string[] others =
        [
            "\u1E9E", "\u01FE", "\u01FF", "\u0130", "\u0131", "\u00DE", "\u00FE", "\u00F0", "\u00D0", "\uFB2C", "\uFB01",
            "\uFF21", "a\u0301\u0300", "\u0301", "\u0301 \u0301", "Shop \U0001F600", "\U0001D400\U00010400",
        ];

        return AssertParityAsync(marks.Concat(letters).Concat(others), FilterKey);
    }

    // The sweep calls the fold itself: PayeeSearchText trims first, which would drop a scalar that is white space.
    [Fact]
    public Task The_fold_equals_the_stored_search_key_for_every_scalar_of_the_swept_ranges()
    {
        (int First, int Last)[] ranges = [(0x0020, 0x052F), (0x1E00, 0x1FFF), (0x3040, 0x30FF), (0xAC00, 0xD7A3)];
        var names = ranges
            .SelectMany(r => Enumerable.Range(r.First, r.Last - r.First + 1))
            .Where(c => !char.IsControl((char)c))
            .SelectMany(c => new[] { ((char)c).ToString(), (char)c + "\u0301" });

        return AssertParityAsync(names, PayeeSearchFold.Fold);
    }
}
