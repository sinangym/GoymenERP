using GoymenERP.Api.Endpoints;
using GoymenERP.Modules.Counterparty.Application.Contracts;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// UX-04: the Finance list's party display host. Cari's company-scoped batch read (proven against SQL Server by
/// CounterpartyPartyDisplayBatchReadSqlServerRelationalAcceptanceTests: other company, inactive and missing parties are
/// omitted) is a synthetic source here, so these facts prove the host: bounded batches of the list's own ids, the
/// current company and actor passed through, an omitted party left without a display, and a denied or unavailable
/// answer leaving every display null instead of failing the list. SENTETIK.
/// </summary>
public sealed class FinancePartyDisplayHostTests
{
    private static readonly Guid Company = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private const string Actor = "SENTETIK-finans";

    [Fact]
    public async Task Found_parties_get_their_display_an_omitted_or_foreign_party_gets_none_and_ids_go_in_bounded_batches()
    {
        Guid[] parties = [.. Enumerable.Range(1, 205).Select(index => new Guid(index, 0, 0, new byte[8]))];
        var omitted = parties[7];
        var foreign = Guid.Parse("99999999-9999-9999-9999-999999999999");
        var source = new SyntheticSource(request => new CounterpartyPartyDisplayBatchReadAnswerV1(
            CounterpartyPartyDisplayBatchReadOutcomeV1.Found,
            [.. request.PartyIds.Where(id => id != omitted).Select(id => new CounterpartyPartyDisplayV1(id, $"CAR-{id:N}"[..10], "SENTETIK UNVAN", null)),
                new CounterpartyPartyDisplayV1(foreign, "CAR-999999", "SENTETIK BASKA", null)]));

        var displays = await new FinancePartyDisplayHost(source).ReadAsync(Company, Actor, [.. parties, parties[0], Guid.Empty], default);

        Assert.Equal(204, displays.Count);
        Assert.False(displays.ContainsKey(omitted));
        Assert.False(displays.ContainsKey(foreign));
        Assert.Equal(("SENTETIK UNVAN", (string?)null), (displays[parties[0]].LegalName, displays[parties[0]].TradeName));
        Assert.Equal([100, 100, 5], source.Requests.Select(request => request.PartyIds.Count));
        Assert.All(source.Requests, request => Assert.Equal((Company, Actor), (request.CompanyId, request.ActorId)));
        Assert.Equal(205, source.Requests.SelectMany(request => request.PartyIds).Distinct().Count());
    }

    [Theory]
    [InlineData(CounterpartyPartyDisplayBatchReadOutcomeV1.Denied)]
    [InlineData(CounterpartyPartyDisplayBatchReadOutcomeV1.Unavailable)]
    public async Task A_denied_or_unavailable_answer_leaves_every_display_null(CounterpartyPartyDisplayBatchReadOutcomeV1 outcome)
    {
        var party = Guid.Parse("22222222-2222-2222-2222-222222222222");
        var source = new SyntheticSource(_ => new CounterpartyPartyDisplayBatchReadAnswerV1(outcome,
            [new CounterpartyPartyDisplayV1(party, "CAR-000001", "SENTETIK", null)]));

        Assert.Empty(await new FinancePartyDisplayHost(source).ReadAsync(Company, Actor, [party], default));
    }

    [Fact]
    public async Task A_failure_escaping_cari_or_a_denied_later_batch_leaves_every_display_null()
    {
        Guid[] parties = [.. Enumerable.Range(1, 150).Select(index => new Guid(index, 0, 0, new byte[8]))];
        var throwing = new SyntheticSource(_ => throw new InvalidOperationException("SENTETIK beklenmeyen hata"));
        Assert.Empty(await new FinancePartyDisplayHost(throwing).ReadAsync(Company, Actor, parties, default));

        // All or nothing: the first batch answers, the second is denied; no partial display is shown.
        var calls = 0;
        var secondDenied = new SyntheticSource(request => ++calls == 1
            ? new CounterpartyPartyDisplayBatchReadAnswerV1(CounterpartyPartyDisplayBatchReadOutcomeV1.Found,
                [.. request.PartyIds.Select(id => new CounterpartyPartyDisplayV1(id, "CAR-000001", "SENTETIK", null))])
            : new CounterpartyPartyDisplayBatchReadAnswerV1(CounterpartyPartyDisplayBatchReadOutcomeV1.Denied, []));
        Assert.Empty(await new FinancePartyDisplayHost(secondDenied).ReadAsync(Company, Actor, parties, default));
        Assert.Equal(2, secondDenied.Requests.Count);
    }

    [Fact]
    public async Task A_cancelled_read_is_not_swallowed()
    {
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();
        var source = new SyntheticSource(_ => throw new OperationCanceledException(cancelled.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new FinancePartyDisplayHost(source)
            .ReadAsync(Company, Actor, [Guid.Parse("33333333-3333-3333-3333-333333333333")], cancelled.Token));
    }

    [Fact]
    public async Task No_party_means_no_call()
    {
        var source = new SyntheticSource(_ => throw new InvalidOperationException("not called"));
        Assert.Empty(await new FinancePartyDisplayHost(source).ReadAsync(Company, Actor, [Guid.Empty], default));
        Assert.Empty(source.Requests);
    }

    private sealed class SyntheticSource(Func<CounterpartyPartyDisplayBatchReadRequestV1, CounterpartyPartyDisplayBatchReadAnswerV1> answer)
        : ICounterpartyPartyDisplayBatchReadServiceV1
    {
        public List<CounterpartyPartyDisplayBatchReadRequestV1> Requests { get; } = [];

        public Task<CounterpartyPartyDisplayBatchReadAnswerV1> ReadAuthorizedAsync(CounterpartyPartyDisplayBatchReadRequestV1 request,
            CancellationToken cancellationToken = default)
        {
            Requests.Add(request);
            return Task.FromResult(answer(request));
        }
    }
}
