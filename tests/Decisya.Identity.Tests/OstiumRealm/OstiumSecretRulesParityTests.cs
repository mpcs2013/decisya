using DecisyaSecretRules = Decisya.AppHost.RealmSecretRules;
using OstiumSecretRules = Ostium.Keycloak.Realm.RealmSecretRules;

namespace Decisya.Identity.Tests;

/// <summary>
/// #375 D-1 (a): the AppHost keeps its own start-up check (<c>Decisya.AppHost.RealmSecretRules</c>,
/// linked into this project as source, no Ostium package in <c>src/</c>). The tests feed Ostium's secret
/// rule the same values, and this case table runs both rules over the same strings and compares the
/// verdicts. "Replaced" holds for the tests; "proven equal" holds for the AppHost line. Values appear
/// only in the cases; a failure names the row label and the two verdicts, never a value.
/// </summary>
[Trait("Category", "Unit")]
public sealed class OstiumSecretRulesParityTests
{
    private static readonly int[] Lengths = [1, 15, 16, 17, 31, 32, 33, 64, 127, 128, 129, 200];

    private static readonly char[] ForbiddenCharacters =
    [
        '"', '\\', '$', '{', '}', ' ', '\t', '!', '@', '#', '.', ',', ';', ':', '/', '+', '=', '%', '&', '*',
        '\0', '\r', 'é', '٣', 'Ａ',
    ];

    [Fact]
    public void The_length_constants_are_equal_in_both_rules()
    {
        OstiumSecretRules.ClientSecretMinLength.Should().Be(DecisyaSecretRules.ClientSecretMinLength);
        OstiumSecretRules.ClientSecretMaxLength.Should().Be(DecisyaSecretRules.ClientSecretMaxLength);
        OstiumSecretRules.DevPasswordMinLength.Should().Be(DecisyaSecretRules.DevPasswordMinLength);
        OstiumSecretRules.DevPasswordMaxLength.Should().Be(DecisyaSecretRules.DevPasswordMaxLength);
    }

    [Fact]
    public void Both_rules_give_the_same_verdict_for_every_row_of_the_case_table()
    {
        var rows = Rows();
        var differing = new List<string>();
        var accepted = 0;
        var rejected = 0;

        foreach (var (label, value) in rows)
        {
            var clientDecisya = Verdict(() => DecisyaSecretRules.IsValidClientSecret(value));
            var clientOstium = Verdict(() => OstiumSecretRules.IsValidClientSecret(value!));
            var passwordDecisya = Verdict(() => DecisyaSecretRules.IsValidDevPassword(value));
            var passwordOstium = Verdict(() => OstiumSecretRules.IsValidDevPassword(value!));

            if (clientDecisya != clientOstium)
            {
                differing.Add($"client secret, row '{label}': Decisya {clientDecisya}, Ostium {clientOstium}");
            }

            if (passwordDecisya != passwordOstium)
            {
                differing.Add($"dev password, row '{label}': Decisya {passwordDecisya}, Ostium {passwordOstium}");
            }

            accepted += (clientDecisya == "accepts" ? 1 : 0) + (passwordDecisya == "accepts" ? 1 : 0);
            rejected += (clientDecisya == "rejects" ? 1 : 0) + (passwordDecisya == "rejects" ? 1 : 0);
        }

        differing.Should().BeEmpty("the two rules must agree on every row; differing rows: " + string.Join("; ", differing));

        // A parity table that only ever accepts, or only ever rejects, would agree for the wrong reason.
        accepted.Should().BeGreaterThan(10);
        rejected.Should().BeGreaterThan(50);
    }

    /// <summary>
    /// A pinned divergence, found while building the table (G3 D-1 input). Decisya's rule anchors with
    /// <c>$</c>, which .NET lets match before one final line feed, so a value with exactly one trailing
    /// line feed passes. Ostium's rule anchors with <c>\z</c> and rejects it. The AppHost is not changed
    /// in this issue, so the divergence is pinned here in both directions: when the AppHost rule is
    /// fixed this test fails and the two rows move into the parity table above.
    /// </summary>
    [Fact]
    public void A_trailing_line_feed_is_the_one_pinned_divergence_Decisya_accepts_and_Ostium_rejects()
    {
        var clientSecret = new string('a', 40) + "\n";
        var password = new string('a', 20) + "\n";

        DecisyaSecretRules.IsValidClientSecret(clientSecret).Should().BeTrue("pinned: the AppHost rule's '$' anchor accepts one trailing line feed");
        OstiumSecretRules.IsValidClientSecret(clientSecret).Should().BeFalse("Ostium anchors with \\z");
        DecisyaSecretRules.IsValidDevPassword(password).Should().BeTrue("pinned: the AppHost rule's '$' anchor accepts one trailing line feed");
        OstiumSecretRules.IsValidDevPassword(password).Should().BeFalse("Ostium anchors with \\z");
    }

    private static List<(string Label, string? Value)> Rows()
    {
        var rows = new List<(string Label, string? Value)>
        {
            ("null", null),
            ("empty", string.Empty),
            ("spaces only", "   "),
            ("tab only", "\t"),
            ("line feed only", "\n"),
            ("leading line feed", "\n" + new string('a', 40)),
            ("embedded line feed", new string('a', 20) + "\n" + new string('a', 20)),
            ("trailing carriage return and line feed", new string('a', 40) + "\r\n"),
            ("whole charset, 36 chars", string.Concat(Enumerable.Repeat("Az09_-", 6))),
            ("hyphens only, 40 chars", new string('-', 40)),
            ("underscores only, 40 chars", new string('_', 40)),
            ("digits only, 40 chars", new string('7', 40)),
            ("hex, 16 chars", Canaries.SecretShaped(16)),
            ("hex, 32 chars", Canaries.SecretShaped(32)),
            ("hex, 64 chars", Canaries.SecretShaped(64)),
            ("client secret placeholder literal", DecisyaSecretRules.BffClientSecretPlaceholderLiteral),
            ("dev password placeholder literal", DecisyaSecretRules.DevUserPasswordPlaceholderLiteral),
            ("legacy env client secret placeholder literal", DecisyaSecretRules.LegacyEnvPrefixedBffClientSecretPlaceholderLiteral),
            ("legacy env dev password placeholder literal", DecisyaSecretRules.LegacyEnvPrefixedDevUserPasswordPlaceholderLiteral),
        };

        foreach (var length in Lengths)
        {
            rows.Add(($"{length} letters", new string('a', length)));
        }

        foreach (var character in ForbiddenCharacters)
        {
            rows.Add(($"40 letters then U+{(int)character:X4}", new string('a', 40) + character));
            rows.Add(($"U+{(int)character:X4} then 40 letters", character + new string('a', 40)));
        }

        return rows;
    }

    /// <summary>"accepts", "rejects" or the exception type name, so a rule that throws on a row is a visible difference, not a crash.</summary>
    private static string Verdict(Func<bool> rule)
    {
        try
        {
            return rule() ? "accepts" : "rejects";
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return "throws " + exception.GetType().Name;
        }
    }
}
