using Decisya.Modules.Ledger.Domain;
using Decisya.SharedKernel.Tenancy;
using NodaTime;

namespace Decisya.Modules.Ledger.Tests;

/// <summary>
/// Issue #462, G2 R-462-3 and G3 M462-04 (a): the offer is open only while it is pending (a missing row means pending)
/// and the space holds no category; and the book's three transitions leave only the pending state, so an answer is never
/// undone or replaced. No database, no host.
/// </summary>
[Trait("Category", "Unit")]
public sealed class StarterOfferRuleTests
{
    private static readonly TenantId Tenant = TenantId.From(Guid.Parse("7c9e6679-7425-40de-944b-e07fc1f90ae7"));

    private static readonly Instant Now = Instant.FromUtc(2026, 12, 29, 9, 0);

    [Fact]
    public void The_offer_is_open_only_when_pending_or_unstored_and_no_category_is_held()
    {
        StarterOfferRule.IsOpen(null, 0).Should().BeTrue("a missing book row means pending");
        StarterOfferRule.IsOpen(StarterOffer.Pending, 0).Should().BeTrue();
        StarterOfferRule.IsOpen(null, 1).Should().BeFalse();
        StarterOfferRule.IsOpen(StarterOffer.Pending, 1).Should().BeFalse("a defect that left the book pending does not reopen it");

        foreach (var closed in new[] { StarterOffer.Accepted, StarterOffer.Declined, StarterOffer.Withdrawn })
        {
            StarterOfferRule.IsOpen(closed, 0).Should().BeFalse(closed.ToString());
            StarterOfferRule.IsOpen(closed, 1).Should().BeFalse(closed.ToString());
        }
    }

    [Fact]
    public void A_pending_book_can_be_accepted_or_declined_or_withdrawn()
    {
        var accepted = CategoryBook.Open(Tenant, Now);
        accepted.Accept();
        var declined = CategoryBook.Open(Tenant, Now);
        declined.Decline();
        var withdrawn = CategoryBook.Open(Tenant, Now);
        withdrawn.Withdraw();

        accepted.StarterOffer.Should().Be(StarterOffer.Accepted);
        declined.StarterOffer.Should().Be(StarterOffer.Declined);
        withdrawn.StarterOffer.Should().Be(StarterOffer.Withdrawn);
    }

    [Fact]
    public void No_transition_leaves_an_answered_or_withdrawn_offer()
    {
        Action<CategoryBook>[] transitions = [b => b.Accept(), b => b.Decline(), b => b.Withdraw()];

        foreach (var first in transitions)
        {
            foreach (var second in transitions)
            {
                var book = CategoryBook.Open(Tenant, Now);
                first(book);
                var state = book.StarterOffer;

                var act = () => second(book);

                act.Should().Throw<InvalidOperationException>(state.ToString());
                book.StarterOffer.Should().Be(state, "a refused transition changes nothing");
            }
        }
    }
}
