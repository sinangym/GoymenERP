using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Settings.UnitTests;

/// <summary>Whose independent approval a manual rate needs (user decision of 23 December 2026). SENTETIK / NOT_ENV.</summary>
public sealed class ExchangeRateApprovalRuleV1Tests
{
    private const string Finance = "f1111111-1111-4111-8111-111111111111";
    private const string General = "e2222222-2222-4222-8222-222222222222";
    private const string Clerk = "c3333333-3333-4333-8333-333333333333";

    [Theory]
    [InlineData(Finance, General, Clerk, "AwaitingApproval", "Finance", Finance)]
    [InlineData(Finance, General, General, "AwaitingApproval", "Finance", Finance)]
    [InlineData(Finance, General, Finance, "AwaitingApproval", "General", General)]
    [InlineData(Finance, General, Finance + "|" + Clerk, "AwaitingApproval", "General", General)]
    [InlineData(Finance, General, Finance + "|" + General, "NoIndependentApprover", null, null)]
    [InlineData(Finance, Finance, Finance, "NoIndependentApprover", null, null)]
    [InlineData(Finance, Finance, Clerk, "AwaitingApproval", "Finance", Finance)]
    [InlineData(null, General, Clerk, "DutiesNotDefined", null, null)]
    [InlineData(Finance, null, Clerk, "DutiesNotDefined", null, null)]
    public void The_approver_is_the_first_duty_whose_person_never_changed_the_rate(string? finance, string? general, string changers,
        string situation, string? duty, string? person)
    {
        var approver = ExchangeRateApprovalRuleV1.Approver(Id(finance), Id(general), changers.Split('|'));
        Assert.Equal(new ExchangeRateApproverV1(situation, duty, Id(person)), approver);
    }

    // inceleme: a rate nobody is named for is not approved by anybody.
    [Theory]
    [InlineData]
    [InlineData("")]
    [InlineData(Clerk, " ")]
    [InlineData("00000000-0000-0000-0000-000000000000")]
    public void An_unknown_changer_leaves_no_independent_approver(params string[] changers) =>
        Assert.Equal(new ExchangeRateApproverV1("NoIndependentApprover", null, null),
            ExchangeRateApprovalRuleV1.Approver(Id(Finance), Id(General), changers));

    [Theory]
    [InlineData(General, General, true)]
    [InlineData(Finance, General, false)]
    [InlineData(Clerk, General, false)]
    // Before the first record nobody publishes: it is set up by two people.
    [InlineData(Clerk, null, false)]
    [InlineData(null, null, false)]
    public void Only_the_permanent_general_duty_publishes_the_duties(string? actor, string? holder, bool allowed) =>
        Assert.Equal(allowed, ExchangeRateApprovalDutyPublisherRuleV1.MayPublish(actor, Id(holder)));

    [Theory]
    [InlineData(0, false, "Initial")]
    [InlineData(1, false, null)]
    [InlineData(4, true, "Recovery")]
    public void The_setup_is_open_only_before_the_first_record_and_while_the_general_dutys_account_is_closed(long version, bool closed, string? kind) =>
        Assert.Equal(kind, ExchangeRateDutiesSetupRuleV1.OpenKind(version, closed));

    [Theory]
    [InlineData(Clerk, true)]
    [InlineData(Finance, false)]
    [InlineData(General, false)]
    [InlineData(null, false)]
    [InlineData(" ", false)]
    public void Nobody_starts_a_setup_that_makes_them_an_approver(string? actor, bool allowed) =>
        Assert.Equal(allowed, ExchangeRateDutiesSetupRuleV1.MayStart(actor, Guid.Parse(Finance), Guid.Parse(General)));

    [Theory]
    [InlineData("77777777-7777-4777-8777-777777777777", true)]
    [InlineData(Clerk, false)]
    [InlineData(Finance, false)]
    [InlineData(General, false)]
    [InlineData("88888888-8888-4888-8888-888888888888", false)]
    [InlineData(null, false)]
    public void A_setup_is_approved_by_nobody_who_started_it_or_is_named_in_it(string? actor, bool allowed) =>
        Assert.Equal(allowed, ExchangeRateDutiesSetupRuleV1.MayApprove(actor, Clerk.ToUpperInvariant(), Guid.Parse(Finance), Guid.Parse(General),
            Guid.Parse("88888888-8888-4888-8888-888888888888")));

    [Theory]
    [InlineData(General, Finance, General, true)]
    [InlineData(General, null, General, true)]
    [InlineData(General, General, General, false)]
    [InlineData(General, Finance, Clerk, false)]
    public void The_publisher_never_takes_the_finance_duty(string actor, string? holder, string newFinance, bool refused) =>
        Assert.Equal(refused, ExchangeRateApprovalDutyPublisherRuleV1.TakesFinanceDuty(actor, Id(holder), Guid.Parse(newFinance)));

    [Fact]
    public void A_changer_is_recognised_whatever_the_text_form_of_the_identifier_is()
    {
        Assert.True(ExchangeRateApprovalRuleV1.IsPerson(Finance.ToUpperInvariant(), Guid.Parse(Finance)));
        Assert.True(ExchangeRateApprovalRuleV1.IsPerson(Guid.Parse(Finance).ToString("N"), Guid.Parse(Finance)));
        Assert.False(ExchangeRateApprovalRuleV1.IsPerson("SENTETIK", Guid.Parse(Finance)));
        Assert.False(ExchangeRateApprovalRuleV1.IsPerson(Guid.Empty.ToString(), Guid.Empty));
    }

    private static Guid? Id(string? text) => text is null ? null : Guid.Parse(text);
}
