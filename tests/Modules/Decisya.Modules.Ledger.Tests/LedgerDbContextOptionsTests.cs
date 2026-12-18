using Decisya.Modules.Ledger.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Npgsql;

namespace Decisya.Modules.Ledger.Tests;

/// <summary>
/// Issue #413, G3 M413-04 (d) and G2 "the Npgsql error-detail exception": a unique-violation detail would carry the payee or
/// note text the module now stores, so <c>LedgerDbContextOptions.WithoutErrorDetail</c> forces the Npgsql error-detail switch
/// OFF whatever the configured string says, and <c>Configure</c> hands EF only that string. Same shape as the
/// <c>IdentityOpsConnection</c> test. No database, no host, no connection is opened.
/// </summary>
[Trait("Category", "Unit")]
public sealed class LedgerDbContextOptionsTests
{
    private const string Placeholder = "Host=db.invalid;Database=decisya;Username=placeholder;Password=placeholder";

    [Fact]
    public void WithoutErrorDetail_turns_a_string_that_holds_Include_Error_Detail_true_into_one_where_the_switch_is_false()
    {
        var result = new NpgsqlConnectionStringBuilder(LedgerDbContextOptions.WithoutErrorDetail(Placeholder + ";Include Error Detail=true"));

        result.IncludeErrorDetail.Should().BeFalse();
    }

    [Fact]
    public void WithoutErrorDetail_overrides_the_switch_set_through_the_builders_property_too()
    {
        var on = new NpgsqlConnectionStringBuilder(Placeholder) { IncludeErrorDetail = true }.ConnectionString;
        on.Should().Contain("Include Error Detail", "the fixture really sets the switch on");

        new NpgsqlConnectionStringBuilder(LedgerDbContextOptions.WithoutErrorDetail(on)).IncludeErrorDetail.Should().BeFalse();
    }

    [Fact]
    public void WithoutErrorDetail_leaves_a_string_without_the_switch_with_the_switch_off()
    {
        new NpgsqlConnectionStringBuilder(LedgerDbContextOptions.WithoutErrorDetail(Placeholder)).IncludeErrorDetail.Should().BeFalse();
    }

    [Fact]
    public void WithoutErrorDetail_changes_nothing_else_in_the_string()
    {
        var result = new NpgsqlConnectionStringBuilder(LedgerDbContextOptions.WithoutErrorDetail(Placeholder + ";Include Error Detail=true"));

        result.Host.Should().Be("db.invalid");
        result.Database.Should().Be("decisya");
        result.Username.Should().Be("placeholder");
        result.Password.Should().Be("placeholder");
    }

    [Fact]
    public void Configure_hands_EF_the_string_with_the_switch_off()
    {
        var builder = new DbContextOptionsBuilder<LedgerDbContext>();

        LedgerDbContextOptions.Configure(builder, Placeholder + ";Include Error Detail=true");

        var extension = builder.Options.Extensions.OfType<RelationalOptionsExtension>().Should().ContainSingle().Which;
        new NpgsqlConnectionStringBuilder(extension.ConnectionString).IncludeErrorDetail.Should().BeFalse();
    }

    [Fact]
    public void Configure_with_a_missing_builder_or_a_blank_string_is_an_argument_error()
    {
        var noBuilder = () => LedgerDbContextOptions.Configure(null!, Placeholder);
        var blank = () => LedgerDbContextOptions.Configure(new DbContextOptionsBuilder<LedgerDbContext>(), "  ");

        noBuilder.Should().Throw<ArgumentNullException>();
        blank.Should().Throw<ArgumentException>();
    }
}
