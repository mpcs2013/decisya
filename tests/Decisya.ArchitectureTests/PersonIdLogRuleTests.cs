using Decisya.ArchitectureTests.Fixtures.TenancyViolations.PersonalDataLogs;
using Green = Decisya.ArchitectureTests.Fixtures.TenancyCompliant.PersonalDataLogs;

namespace Decisya.ArchitectureTests;

/// <summary>
/// Issue #401, G2 rule R-P21 (I-1a step) and G1 Story 8 scenario 2 (last bullet): the personal-data catalogue lists
/// the person id, the identity subject and the link's identity-id property under <c>user-identifier</c>, logging the
/// value of a person id through <c>ToCanonicalString()</c> or <c>Value</c> is reported, and logging the id whole
/// passes (it is masked). The same rule stays green over <c>src</c> (<c>PersonalDataLogRuleTests.R7</c>).
/// </summary>
[Trait("Category", "Architecture")]
public class PersonIdLogRuleTests
{
    private const string UserIdentifier = "user-identifier";

    private static readonly PersonalDataCatalogue Catalogue = PersonalDataCatalogue.Load();

    private static readonly Lazy<PersonalDataEvaluation> Red = new(() =>
        PersonalDataLogRule.Evaluate([typeof(PersonIdCanonicalLogged).Assembly.Location], Catalogue));

    private static readonly Lazy<PersonalDataEvaluation> GreenRun = new(() =>
        PersonalDataLogRule.Evaluate([typeof(Green.PersonIdLoggedWhole).Assembly.Location], Catalogue));

    [Fact]
    public void The_catalogue_lists_the_person_id_the_identity_subject_and_the_link_identity_id_under_user_identifier()
    {
        var category = Catalogue.Categories.Single(c => c.Id == UserIdentifier);

        category.Members.Should().Contain("Decisya.SharedKernel.Identity.PersonId::Value");
        category.Members.Should().Contain("Decisya.SharedKernel.Identity.PersonId::ToCanonicalString");
        category.Members.Should().Contain("Decisya.Modules.IdentityOps.Contracts.IdentitySubject::Value");
        category.Members.Should().Contain("Decisya.Modules.IdentityOps.Domain.IdentityLink::IdentityId");
        category.MemberNames.Should().Contain("PersonId");
        category.Types.Should().Contain("Decisya.SharedKernel.Identity.PersonId");
        category.Types.Should().Contain("Decisya.Modules.IdentityOps.Contracts.IdentitySubject");
    }

    /// <summary>#402, G2 "Catalogue step" (R-P21, I-1b): the retired members left, the new ones and the new masker are in.</summary>
    [Fact]
    public void The_catalogue_follows_the_person_id_move_of_the_actor_and_the_member_key()
    {
        var category = Catalogue.Categories.Single(c => c.Id == UserIdentifier);

        category.Members.Should().Contain("Decisya.Modules.Audit.Domain.AuditRecord::ActorPersonId");
        category.Members.Should().Contain("Decisya.Modules.Tenancy.Domain.Membership::PersonId");
        category.Members.Should().Contain("Decisya.Api.Authentication.CallerIdentity::UserId");
        category.Members.Should().Contain("Decisya.Api.Authentication.WhoAmIResponse::UserId");
        category.Members.Should().Contain("Decisya.Api.Messaging.EnvelopeFacts::TryReadCaller");
        category.Members.Should().NotContain(
            ["Decisya.SharedKernel.Tenancy.ICurrentCaller::UserId", "Decisya.Modules.Tenancy.Domain.Membership::UserId",
             "Decisya.Modules.Tenancy.Contracts.MemberDto::UserId", "Decisya.Modules.Audit.Domain.AuditRecord::ActorUserId"],
            "the members no longer exist");
        category.MemberNames.Should().Contain(["ActorPersonId", "UserId", "ActorUserId"], "UserId and ActorUserId stay as names that catch a reintroduction");
        Catalogue.Maskers.Should().Contain("Decisya.ServiceDefaults.Logging.UserIdHasher::HashPerson");
    }

    [Theory]
    [InlineData(typeof(PersonIdCanonicalLogged))]
    [InlineData(typeof(PersonIdValueLogged))]
    [InlineData(typeof(IdentitySubjectValueLogged))]
    [InlineData(typeof(ActorPersonIdGuidLogged))]
    public void Logging_the_value_of_a_person_id_or_an_identity_subject_is_reported_as_a_user_identifier(Type fixture)
    {
        var site = $"{fixture.FullName}::Run";

        Red.Value.Findings.Should().Contain(f => string.Equals(f.Site, site, StringComparison.Ordinal) && f.CategoryId == UserIdentifier);
    }

    [Fact]
    public void Logging_a_person_id_whole_is_not_reported_because_it_is_masked()
    {
        var site = typeof(Green.PersonIdLoggedWhole).FullName!;

        var findings = GreenRun.Value.Findings.Where(f => f.Site.StartsWith(site, StringComparison.Ordinal)).ToList();

        findings.Should().BeEmpty(string.Join("; ", findings));
    }
}
