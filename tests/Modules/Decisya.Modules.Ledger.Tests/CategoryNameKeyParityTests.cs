using System.Globalization;
using Decisya.Modules.Ledger.Domain;
using Decisya.Modules.Ledger.Tests.TestSupport;
using Decisya.TestInfrastructure;
using static Decisya.Modules.Ledger.Tests.TestSupport.TransactionHarness;

namespace Decisya.Modules.Ledger.Tests;

/// <summary>
/// Issue #460, G2 R-460-12: <c>CategoryName.Key</c> (.NET) equals the generated <c>name_key</c> column (Postgres) over a
/// fixed corpus. The refused scalar values of the same rule are in <c>CategoryDomainTests</c>. A difference means the
/// server's pre-check and reserved-name check compare another value than the database stores.
/// </summary>
[Trait("Category", "Integration")]
public sealed class CategoryNameKeyParityTests(PostgresFixture pg)
{
    private static readonly string[] Corpus =
    [
        "Food", "FOOD", "Bills & Utilities", "123 %",
        "\u00C0\u00C9\u00CE\u00D5\u00DC", "\u00E0\u00E9\u00EE\u00F5\u00FC",
        "E\u0301tude", "\u00C9tude", "A\u030Angstro\u0308m", "\u212Bngstr\u00F6m",
        "\u03A3\u039F\u03A6\u0399\u0391", "\u03A3\u03AF\u03C3\u03C5\u03C6\u03BF\u03C2",
        "\u041F\u0440\u0438\u0432\u0435\u0442 \u041C\u0418\u0420",
        "\u0130stanbul", "IRMAK", "\u0131rmak", "I\u0307stanbul",
        "Stra\u00DFe", "STRASSE", "\u1E9E",
    ];

    private static async Task<(string Server, string Database)> KeysAsync(LedgerHarness h, string name, CancellationToken ct)
    {
        CategoryName.TryCreate(name, out var accepted).Should().BeTrue(Hex(name));
        var id = Guid.CreateVersion7();
        await h.ExecuteAsOwnerAsync(
            "INSERT INTO ledger.categories (id, tenant_id, name, created_at) " +
            $"VALUES ('{id:D}', gen_random_uuid(), '{name.Replace("'", "''", StringComparison.Ordinal)}', now())",
            ct);
        var stored = (await h.QueryAsOwnerAsync($"SELECT name_key FROM ledger.categories WHERE id = '{id:D}'", ct)).Single();
        return (accepted.Key, stored);
    }

    private static string Hex(string text) =>
        string.Join(" ", text.Select(c => ((int)c).ToString("X4", CultureInfo.InvariantCulture)));

    [Fact]
    public async Task The_server_key_equals_the_stored_name_key_over_the_corpus()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        var differences = new List<string>();

        foreach (var name in Corpus)
        {
            var (server, database) = await KeysAsync(h, name, ct);
            if (!string.Equals(server, database, StringComparison.Ordinal))
            {
                differences.Add($"name [{Hex(name)}]: server [{Hex(server)}], database [{Hex(database)}]");
            }
        }

        differences.Should().BeEmpty("CategoryName.Key and name_key are one function");
    }

    // R-477-7 (M477-03 (c)): the payee filter folds with the same function the database uses for payees.name_key.
    [Fact]
    public async Task The_payee_filter_key_equals_the_stored_payee_name_key_over_the_corpus()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        string[] payees =
        [
            .. Corpus, "Caf\u00E9 Noord", "Cafe\u0301 Noord", "ALBERT HEIJN 1521", "100% Juice", "a_b", "back\\slash",
        ];
        var differences = new List<string>();

        foreach (var name in payees)
        {
            PayeeSearchText.TryCreate(name, out var search).Should().BeTrue(Hex(name));
            var id = Guid.CreateVersion7();
            await h.ExecuteAsOwnerAsync(
                "INSERT INTO ledger.payees (id, tenant_id, name, created_at) " +
                $"VALUES ('{id:D}', gen_random_uuid(), '{name.Replace("'", "''", StringComparison.Ordinal)}', now())",
                ct);
            var stored = (await h.QueryAsOwnerAsync($"SELECT name_key FROM ledger.payees WHERE id = '{id:D}'", ct)).Single();
            if (!string.Equals(search!.Value.Key, stored, StringComparison.Ordinal))
            {
                differences.Add($"name [{Hex(name)}]: server [{Hex(search.Value.Key)}], database [{Hex(stored)}]");
            }
        }

        differences.Should().BeEmpty("TextKey.Fold and payees.name_key are one function");
    }

    // M460-04 (c): the reserved names are compared on the key, so no accepted name may be stored under a reserved key.
    [Theory]
    [InlineData("Uncategor\u0130sed")]
    [InlineData("UNCATEGOR\u0130ZED")]
    public async Task No_accepted_name_is_stored_under_a_reserved_key(string name)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        if (!CategoryName.TryCreate(name, out _))
        {
            return;
        }

        var (_, database) = await KeysAsync(h, name, ct);

        database.Should().NotBe("uncategorised").And.NotBe("uncategorized");
    }
}
