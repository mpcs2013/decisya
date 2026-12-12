using System.Security.Cryptography;
using System.Text.Json;

namespace Decisya.ContractTests;

/// <summary>
/// #342 G2 D7 (rule R-W8), G3 M342-01 d: the SPA's hand-kept ledger client is locked to one version of the
/// committed <c>openapi/ledger.json</c>. <c>src/Decisya.Web/src/api/ledger-contract.lock.json</c> holds the SHA-256
/// of that document (UTF-8 bytes, CRLF read as LF). A backend change to the document fails this test until the lock
/// is updated, which touches <c>src/Decisya.Web</c> and so runs the Vitest drift check too. Both files must exist
/// and be non-empty, or the test fails.
/// </summary>
[Trait("Category", "Contract")]
public class SpaLedgerClientLockTests
{
    private static readonly string LedgerDocumentPath = SpaSourceFiles.Find(Path.Combine(
        "src", "Modules", "Ledger", "Decisya.Modules.Ledger.Contracts", "openapi", "ledger.json"));

    private static readonly string LockFilePath = SpaSourceFiles.Find(Path.Combine(
        "src", "Decisya.Web", "src", "api", "ledger-contract.lock.json"));

    [Fact]
    public void The_lock_file_holds_the_sha256_of_the_committed_ledger_document()
    {
        var documentBytes = SpaSourceFiles.ReadNonEmpty(LedgerDocumentPath);
        var lockBytes = SpaSourceFiles.ReadNonEmpty(LockFilePath);

        using var lockDocument = JsonDocument.Parse(lockBytes);
        var root = lockDocument.RootElement;

        root.GetProperty("version").GetInt32().Should().Be(1);
        root.GetProperty("source").GetString().Should().Be(
            "src/Modules/Ledger/Decisya.Modules.Ledger.Contracts/openapi/ledger.json");

        var locked = root.GetProperty("sha256").GetString();
        locked.Should().MatchRegex("^[0-9a-f]{64}$", "the lock holds a lower-case hex SHA-256");

        Sha256OfLfNormalised(documentBytes).Should().Be(
            locked,
            "openapi/ledger.json changed: update src/Decisya.Web/src/api/ledger-contract.lock.json and the SPA client together");
    }

    [Fact]
    public void A_crlf_checkout_of_the_document_gives_the_same_hash_as_an_lf_checkout()
    {
        var lf = "{\n  \"a\": 1\n}\n"u8.ToArray();
        var crlf = "{\r\n  \"a\": 1\r\n}\r\n"u8.ToArray();

        Sha256OfLfNormalised(crlf).Should().Be(Sha256OfLfNormalised(lf));
    }

    [Fact]
    public void A_missing_source_file_fails_the_check()
    {
        var missing = Path.Combine(Path.GetTempPath(), "decisya-342-missing-" + Guid.NewGuid().ToString("N") + ".json");

        var act = () => SpaSourceFiles.ReadNonEmpty(missing);

        act.Should().Throw<Exception>();
    }

    [Fact]
    public void An_empty_source_file_fails_the_check()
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

    private static string Sha256OfLfNormalised(byte[] bytes)
    {
        var normalised = new List<byte>(bytes.Length);
        for (var i = 0; i < bytes.Length; i++)
        {
            if (bytes[i] == 0x0D && i + 1 < bytes.Length && bytes[i + 1] == 0x0A)
            {
                continue;
            }

            normalised.Add(bytes[i]);
        }

        return Convert.ToHexStringLower(SHA256.HashData(normalised.ToArray()));
    }
}
