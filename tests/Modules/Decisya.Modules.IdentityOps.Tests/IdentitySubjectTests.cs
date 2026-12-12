using System.Reflection;
using Decisya.Modules.IdentityOps.Contracts;
using Decisya.SharedKernel.Observability;

namespace Decisya.Modules.IdentityOps.Tests;

/// <summary>Issue #401, G2 rule R-P04 (identity subject part): the one input of the resolver, never rendered and never bound.</summary>
[Trait("Category", "Unit")]
public class IdentitySubjectTests
{
    [Theory]
    [InlineData(1)]
    [InlineData(255)]
    public void TryCreate_accepts_one_and_255_characters(int length)
    {
        IdentitySubject.TryCreate(new string('a', length), out var subject).Should().BeTrue();

        subject.Value.Should().HaveLength(length);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" leading")]
    [InlineData("trailing ")]
    [InlineData("tab\there")]
    [InlineData("new\nline")]
    [InlineData("nul\0char")]
    public void TryCreate_refuses_null_empty_surrounding_whitespace_and_a_control_character(string? text)
    {
        IdentitySubject.TryCreate(text, out var subject).Should().BeFalse();

        var value = () => subject.Value;
        value.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void TryCreate_refuses_256_characters()
    {
        IdentitySubject.TryCreate(new string('a', 256), out _).Should().BeFalse();
    }

    [Fact]
    public void ToString_is_three_stars_even_for_a_default_value()
    {
        IdentitySubject.TryCreate("subject-1", out var subject).Should().BeTrue();

        subject.ToString().Should().Be("***");
        default(IdentitySubject).ToString().Should().Be("***");
    }

    [Fact]
    public void Equality_is_ordinal()
    {
        IdentitySubject.TryCreate("Subject", out var upper).Should().BeTrue();
        IdentitySubject.TryCreate("subject", out var lower).Should().BeTrue();
        IdentitySubject.TryCreate("Subject", out var same).Should().BeTrue();

        upper.Should().Be(same);
        (upper == lower).Should().BeFalse();
        upper.GetHashCode().Should().Be(same.GetHashCode());
    }

    [Fact]
    public void The_type_is_Sensitive_has_no_TryParse_and_is_not_IParsable()
    {
        typeof(IdentitySubject).GetCustomAttribute<SensitiveAttribute>().Should().NotBeNull();
        typeof(IdentitySubject).GetMethods(BindingFlags.Public | BindingFlags.Static).Should().NotContain(m => m.Name == "TryParse" || m.Name == "Parse");
        typeof(IdentitySubject).GetInterfaces().Select(i => i.Name).Should().NotContain(name => name.StartsWith("IParsable", StringComparison.Ordinal));
    }
}
