using System.Text.Json;
using Decisya.SharedKernel;

namespace Decisya.ContractTests;

/// <summary>
/// #342 G2 D7 (rule R-W6), G3 M342-01 b/d: the SPA's currency table
/// (<c>src/Decisya.Web/src/money/currency-exponents.json</c>) equals the server's ISO 4217 table in both
/// directions. The server table is read only through <see cref="Currency.TryFromCode"/> over every code
/// AAA to ZZZ (17 576 calls). A missing or empty JSON file fails the test.
/// </summary>
[Trait("Category", "Contract")]
public class SpaCurrencyTableTests
{
    private static readonly string TablePath = SpaSourceFiles.Find(Path.Combine(
        "src", "Decisya.Web", "src", "money", "currency-exponents.json"));

    [Fact]
    public void The_spa_currency_table_equals_the_server_table_in_both_directions()
    {
        var spa = ReadSpaTable();
        var server = SweepServerTable();

        server.Keys.Except(spa.Keys).Should().BeEmpty("every server currency must be in the SPA table");
        spa.Keys.Except(server.Keys).Should().BeEmpty("the SPA table must hold no code the server refuses");

        foreach (var (code, exponent) in server)
        {
            spa[code].Should().Be(exponent, $"the exponent of {code}");
        }
    }

    [Fact]
    public void The_comparison_is_not_vacuous()
    {
        var spa = ReadSpaTable();
        var server = SweepServerTable();

        spa.Count.Should().BeGreaterThan(150);
        server.Count.Should().BeGreaterThan(150);
        spa["EUR"].Should().Be(2);
        spa["JPY"].Should().Be(0);
        spa["KWD"].Should().Be(3);
        spa["CLF"].Should().Be(4);
    }

    [Fact]
    public void A_missing_table_file_fails_the_check()
    {
        var missing = Path.Combine(Path.GetTempPath(), "decisya-342-missing-" + Guid.NewGuid().ToString("N") + ".json");

        var act = () => SpaSourceFiles.ReadNonEmpty(missing);

        act.Should().Throw<Exception>();
    }

    [Fact]
    public void An_empty_table_file_fails_the_check()
    {
        var empty = Path.Combine(Path.GetTempPath(), "decisya-342-empty-" + Guid.NewGuid().ToString("N") + ".json");
        File.WriteAllBytes(empty, []);
        try
        {
            var act = () => SpaSourceFiles.ReadNonEmpty(empty);

            act.Should().Throw<Exception>();
        }
        finally
        {
            File.Delete(empty);
        }
    }

    private static Dictionary<string, int> ReadSpaTable()
    {
        using var document = JsonDocument.Parse(SpaSourceFiles.ReadNonEmpty(TablePath));
        document.RootElement.GetProperty("version").GetInt32().Should().Be(1);

        var entries = document.RootElement.GetProperty("exponents").EnumerateObject()
            .Select(property => (property.Name, Exponent: property.Value.GetInt32()))
            .ToList();

        entries.Select(entry => entry.Name).Should().OnlyHaveUniqueItems("a duplicated code hides a conflicting exponent");

        return entries.ToDictionary(entry => entry.Name, entry => entry.Exponent, StringComparer.Ordinal);
    }

    private static Dictionary<string, int> SweepServerTable()
    {
        var table = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var a = 'A'; a <= 'Z'; a++)
        {
            for (var b = 'A'; b <= 'Z'; b++)
            {
                for (var c = 'A'; c <= 'Z'; c++)
                {
                    var code = new string([a, b, c]);
                    if (Currency.TryFromCode(code, out var currency))
                    {
                        table[code] = currency.MinorUnitExponent;
                    }
                }
            }
        }

        return table;
    }
}
