using System.Text.Json;
using Decisya.Modules.Tenancy.Contracts;
using Decisya.Modules.Tenancy.Domain;
using Decisya.Modules.Tenancy.Infrastructure;
using Decisya.Modules.Tenancy.Tests.TestSupport;
using Decisya.ServiceDefaults.Logging;
using Decisya.SharedKernel.Identity;
using Decisya.SharedKernel.Observability;
using Decisya.SharedKernel.Tenancy;
using Microsoft.EntityFrameworkCore;
using NodaTime;

namespace Decisya.Modules.Tenancy.Tests;

/// <summary>
/// Issue #230, G1 Story 3 (G2 D5), moved to the person id by #402 (G2 note, "Existing tests: meaning versus shape"): the
/// stored person id of a member is masked by its type (<c>PersonId</c> carries <c>[Sensitive]</c>) when the owning object is
/// logged whole through the real masking processor and the <c>decisya-json</c> formatter, <c>MemberDto</c> carries no id
/// member at all, and the attribute changes neither the API JSON nor the EF model. The canary is a synthetic person id.
/// </summary>
[Trait("Category", "Unit")]
public class TenancyUserIdMaskingTests
{
    private static readonly PersonId CanaryPerson = PersonId.From(new Guid("7f3a1c5e-9b2d-4e6f-8a0c-3d5e7f9b1a2c"));

    private static readonly string Canary = CanaryPerson.ToCanonicalString();

    private static readonly JsonSerializerOptions WebOptions = new(JsonSerializerDefaults.Web);

    private static Membership NewMembership() =>
        new(TenantId.Parse(Guid.NewGuid().ToString()), CanaryPerson, TenantRole.Owner, Instant.FromUtc(2026, 1, 1, 0, 0));

    [Fact]
    public void The_masking_attribute_is_on_the_PersonId_type_and_Membership_PersonId_is_of_that_type()
    {
        Attribute.IsDefined(typeof(PersonId), typeof(SensitiveAttribute)).Should().BeTrue();
        typeof(Membership).GetProperty(nameof(Membership.PersonId))!.PropertyType.Should().Be<PersonId>();
        typeof(Membership).GetProperty("UserId").Should().BeNull("the identity id is no longer stored on a membership (ADR-0028)");
    }

    [Fact]
    public void A_Membership_value_is_logged_as_structured_state_and_no_emitted_line_contains_the_canary()
    {
        var membership = NewMembership();

        var line = MaskedLogLine.Write("Member", membership);

        line.Should().NotContain(Canary);
        line.Should().Contain(SensitiveDataMaskingProcessor.Mask);
    }

    [Fact]
    public void A_Membership_passed_whole_to_the_masking_processor_renders_the_person_id_member_as_the_mask()
    {
        var rendered = new SensitiveDataMaskingProcessor().ProcessValue("Member", NewMembership(), out var masked);

        masked.Should().BeTrue();
        var text = rendered as string ?? JsonSerializer.Serialize(rendered);
        text.Should().NotContain(Canary);
        text.Should().Contain(SensitiveDataMaskingProcessor.Mask);
    }

    [Fact]
    public void MemberDto_carries_no_id_member()
    {
        typeof(MemberDto).GetProperties().Select(p => p.Name).Should().BeEquivalentTo([nameof(MemberDto.Role), nameof(MemberDto.IsCaller)]);
        typeof(MemberDto).GetProperties().Should().NotContain(p => p.PropertyType == typeof(PersonId) || p.PropertyType == typeof(Guid));
    }

    [Fact]
    public void A_MemberDto_value_and_list_are_logged_with_their_role_and_flag_and_nothing_to_mask()
    {
        var line = MaskedLogLine.Write("Member", new MemberDto("Owner", IsCaller: true));
        var listLine = MaskedLogLine.Write("Members", new List<MemberDto> { new("Owner", true), new("Member", false) });

        line.Should().NotContain(Canary).And.Contain("Owner");
        listLine.Should().NotContain(Canary);
    }

    [Fact]
    public void ToString_and_interpolation_of_a_Membership_do_not_leak_the_canary()
    {
        var membership = NewMembership();

        membership.ToString().Should().NotContain(Canary);
        $"Failed for {membership}".Should().NotContain(Canary);
        $"Failed for {membership.PersonId}".Should().NotContain(Canary);
    }

    [Fact]
    public void The_MemberDto_JSON_is_exactly_role_and_isCaller()
    {
        var dto = new MemberDto("Owner", IsCaller: true);

        var json = JsonSerializer.Serialize(dto, WebOptions);

        using var document = JsonDocument.Parse(json);
        document.RootElement.EnumerateObject().Select(p => p.Name).Should().BeEquivalentTo(["role", "isCaller"]);
        document.RootElement.GetProperty("role").GetString().Should().Be("Owner");
        document.RootElement.GetProperty("isCaller").GetBoolean().Should().BeTrue();
        dto.Should().Be(new MemberDto("Owner", true));
    }

    [Fact]
    public void The_Tenancy_model_has_no_pending_changes_so_no_migration_is_needed()
    {
        using var db = new TenancyDesignTimeDbContextFactory().CreateDbContext([]);

        db.Database.HasPendingModelChanges().Should().BeFalse("[Sensitive] must not change the EF model or the snapshot (issue #230, G2 D5)");
    }
}
