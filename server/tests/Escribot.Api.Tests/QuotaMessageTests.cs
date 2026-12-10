using Escribot.Api.Ai;
using Escribot.Api.Common;

namespace Escribot.Api.Tests;

public class QuotaMessageTests
{
    private static readonly DateTimeOffset December = new(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset January = new(2027, 1, 1, 0, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Free_user_who_can_upgrade_is_pointed_to_Pro_not_to_an_API_key()
    {
        var message = AiAccessGuard.QuotaMessage(
            AiRequestKind.Evaluation, Plans.Free, "Free", 3, 0, 1, December, January, 100, canUpgrade: true);

        Assert.Equal(
            "You've used your 3 free graded essays for December. Pro gives you 100 a month. Your free graded essays come back on January 1.",
            message);
    }

    [Fact]
    public void Free_user_without_billing_only_hears_when_the_allowance_returns()
    {
        var message = AiAccessGuard.QuotaMessage(
            AiRequestKind.Assist, Plans.Free, "Free", 1, 0, 1, December, January, 1500, canUpgrade: false);

        Assert.Equal(
            "You've used your 1 free coaching request for December. Your free coaching requests come back on January 1.",
            message);
    }

    [Fact]
    public void Pro_user_at_the_cap_gets_the_reset_date_and_no_key_pitch()
    {
        var message = AiAccessGuard.QuotaMessage(
            AiRequestKind.Evaluation, Plans.Pro, "Pro", 1000, 0, 1, December, January, 1000, canUpgrade: false);

        Assert.Equal("You've used all 1,000 graded essays included in Pro this month. They reset on January 1.", message);
        Assert.DoesNotContain("key", message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void A_submission_larger_than_what_is_left_says_how_many_it_needs()
    {
        var message = AiAccessGuard.QuotaMessage(
            AiRequestKind.Evaluation, Plans.Free, "Free", 3, 1, 2, December, January, null, canUpgrade: true);

        Assert.Equal(
            "This submission needs 2 graded essays and you have 1 left this month. Pro gives you unlimited graded essays. Your free graded essays come back on January 1.",
            message);
    }
}
