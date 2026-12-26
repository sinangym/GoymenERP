using GoymenERP.BuildingBlocks.Security;

namespace GoymenERP.Identity.UnitTests;

/// <summary>The decider is another person than everyone who prepared or changed the work. SENTETIK / NOT_ENV.</summary>
public sealed class IndependentPersonV1Tests
{
    private const string One = "a1111111-1111-4111-8111-111111111111";
    private const string Two = "b2222222-2222-4222-8222-222222222222";
    private const string Three = "c3333333-3333-4333-8333-333333333333";
    private const string Nobody = "00000000-0000-0000-0000-000000000000";

    [Theory]
    [InlineData(One, Two, true)]
    [InlineData(One, One, false)]
    [InlineData(One, "A1111111111141118111111111111111", false)]
    [InlineData(One, Two + "|" + One, false)]
    [InlineData(One, Two + "|" + Three, true)]
    [InlineData("SENTETIK-Kisi", "sentetik-kisi", false)]
    [InlineData("SENTETIK-1", "SENTETIK-2", true)]
    [InlineData(One, Two + "| ", false)]
    [InlineData(One, Nobody, false)]
    [InlineData(Nobody, Two, false)]
    [InlineData(null, Two, false)]
    [InlineData(" ", Two, false)]
    public void Only_a_known_person_who_never_touched_the_work_may_decide(string? decider, string workers, bool expected) =>
        Assert.Equal(expected, IndependentPersonV1.MayDecide(decider, workers.Split('|')));

    [Fact]
    public void Work_without_a_named_worker_is_not_open_to_anyone()
    {
        Assert.False(IndependentPersonV1.MayDecide(One, []));
        Assert.False(IndependentPersonV1.MayDecide(One, [null]));
    }

    [Fact]
    public void The_same_person_under_a_second_duty_is_passed_over_and_nobody_may_be_left()
    {
        Guid[] duties = [Guid.Parse(One), Guid.Parse(One), Guid.Parse(Two)];
        Assert.Equal(Guid.Parse(One), IndependentPersonV1.FirstIndependent(duties, [Three]));
        Assert.Equal(Guid.Parse(Two), IndependentPersonV1.FirstIndependent(duties, [Three, One]));
        Assert.Null(IndependentPersonV1.FirstIndependent(duties, [One, Two]));
        Assert.Null(IndependentPersonV1.FirstIndependent([], [Three]));
        Assert.Null(IndependentPersonV1.FirstIndependent([Guid.Empty], [Three]));
    }

    [Fact]
    public void An_unknown_person_is_the_same_as_nobody()
    {
        Assert.False(IndependentPersonV1.IsSame(null, null));
        Assert.False(IndependentPersonV1.IsSame(Nobody, Nobody));
        Assert.True(IndependentPersonV1.IsSame(One, One.ToUpperInvariant()));
    }
}
