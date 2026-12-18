using Decisya.Modules.Entitlements.Application;
using Decisya.SharedKernel.Identity;
using Decisya.SharedKernel.Tenancy;
using Decisya.TestInfrastructure;

namespace Decisya.Modules.Entitlements.Tests;

/// <summary>
/// Issue #402, G1 Story 4 and the G2 "(Story 4)" row: <c>CallerActor.IsKnown</c> is true for a caller with an initialized person,
/// false when <c>PersonId</c> throws <c>InvalidOperationException</c> (no resolved person), and swallows no other exception.
/// </summary>
[Trait("Category", "Unit")]
public class CallerActorTests
{
    private sealed class ThrowingCaller(Exception exception) : ICurrentCaller
    {
        public PersonId PersonId => throw exception;
    }

    private sealed class UninitializedCaller : ICurrentCaller
    {
        public PersonId PersonId => default;
    }

    [Fact]
    public void A_caller_with_an_initialized_person_is_known()
    {
        CallerActor.IsKnown(new TestCurrentCaller { Person = PersonId.New() }).Should().BeTrue();
    }

    [Fact]
    public void A_caller_with_no_resolved_person_is_not_known()
    {
        CallerActor.IsKnown(new TestCurrentCaller { Person = null }).Should().BeFalse();
        CallerActor.IsKnown(new ThrowingCaller(new InvalidOperationException("No person is resolved for this caller."))).Should().BeFalse();
    }

    [Fact]
    public void An_uninitialized_person_is_not_known()
    {
        CallerActor.IsKnown(new UninitializedCaller()).Should().BeFalse();
    }

    [Fact]
    public void Any_other_exception_is_not_swallowed()
    {
        var act = () => CallerActor.IsKnown(new ThrowingCaller(new TimeoutException("boom")));

        act.Should().Throw<TimeoutException>();
    }
}
