using System.Text.Json;
using Decisya.Modules.Audit.Contracts;
using Decisya.Modules.Audit.Domain;
using Decisya.Modules.Audit.Tests.TestSupport;
using Decisya.ServiceDefaults.Logging;
using Decisya.SharedKernel.Identity;
using Decisya.SharedKernel.Observability;
using Decisya.SharedKernel.Tenancy;
using NodaTime;

namespace Decisya.Modules.Audit.Tests;

/// <summary>
/// Issue #230, G1 Story 3 (Marco's option A), moved to the person id by #402 (G2 note, "Existing tests: meaning versus
/// shape"): <c>AuditRecord.ActorPersonId</c> holds the person id of the actor and is masked by its type
/// (<c>PersonId</c> carries <c>[Sensitive]</c>) when the record is logged whole through the real masking processor and the
/// <c>decisya-json</c> formatter. The EF model is covered by the no-pending-changes test in
/// <c>AuditModelAndRegistrationTests</c>. The canary is a synthetic person id.
/// </summary>
[Trait("Category", "Unit")]
public class AuditActorUserIdMaskingTests
{
    private static readonly PersonId CanaryPerson = PersonId.From(new Guid("7f3a1c5e-9b2d-4e6f-8a0c-3d5e7f9b1a2c"));

    private static readonly string Canary = CanaryPerson.ToCanonicalString();

    private static AuditRecord NewRecord() =>
        AuditRecord.Create(
            TenantId.Parse(Guid.NewGuid().ToString()),
            AuditAction.EntitlementsTrialStart,
            featureKey: null,
            CanaryPerson,
            Instant.FromUtc(2026, 1, 1, 0, 0),
            traceId: null);

    [Fact]
    public void ActorPersonId_is_of_the_Sensitive_PersonId_type_and_no_identity_id_member_remains()
    {
        Attribute.IsDefined(typeof(PersonId), typeof(SensitiveAttribute)).Should().BeTrue();
        typeof(AuditRecord).GetProperty(nameof(AuditRecord.ActorPersonId))!.PropertyType.Should().Be<PersonId>();
        typeof(AuditRecord).GetProperty("ActorUserId").Should().BeNull("the identity id is never an audit actor (ADR-0028)");
    }

    [Fact]
    public void An_AuditRecord_is_logged_as_structured_state_and_no_emitted_line_contains_the_canary()
    {
        var line = MaskedLogLine.Write("Record", NewRecord());

        line.Should().NotContain(Canary);
        line.Should().Contain(SensitiveDataMaskingProcessor.Mask);
    }

    [Fact]
    public void An_AuditRecord_passed_whole_to_the_masking_processor_renders_the_actor_person_id_member_as_the_mask()
    {
        var rendered = new SensitiveDataMaskingProcessor().ProcessValue("Record", NewRecord(), out var masked);

        masked.Should().BeTrue();
        var text = rendered as string ?? JsonSerializer.Serialize(rendered);
        text.Should().NotContain(Canary);
        text.Should().Contain(SensitiveDataMaskingProcessor.Mask);
    }
}
