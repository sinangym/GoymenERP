using GoymenERP.Modules.Counterparty.Domain.Parties;

namespace GoymenERP.Counterparty.UnitTests;

/// <summary>
/// KIM-D80: a stored foreign tax identity is changed or removed by maker-checker; one approval by another person. The
/// request keeps the identity it was made against, so the approval can tell that the party moved in the meantime.
/// </summary>
public sealed class PartyForeignTaxIdentityChangeRequestTests
{
    private static readonly DateTimeOffset RequestedAt = DateTimeOffset.UnixEpoch.AddDays(1);

    [Fact]
    public void A_change_is_pending_with_normalized_values_and_the_party_version_it_was_made_on()
    {
        var request = NewRequest(" de ", " DE123456789 ", " fr ", " FR12345678901 ");

        Assert.Equal(PartyForeignTaxIdentityChangeStatus.Pending, request.Status);
        Assert.Equal("DE", request.CurrentCountryCode);
        Assert.Equal("DE123456789", request.CurrentTaxNumber);
        Assert.Equal("FR", request.ProposedCountryCode);
        Assert.Equal("FR12345678901", request.ProposedTaxNumber);
        Assert.False(request.IsRemoval);
        Assert.Equal(3, request.PartyVersionAtRequest);
        Assert.Equal("Yanlış ülke girilmiş", request.Reason);
        Assert.Equal("maker", request.RequestedBy);
        Assert.Null(request.DecidedBy);
        Assert.Equal(1, request.Version);
    }

    [Fact]
    public void A_removal_proposes_neither_country_nor_number_and_a_change_may_leave_the_number_unknown()
    {
        var removal = NewRequest("DE", "DE123456789", null, null);
        Assert.True(removal.IsRemoval);
        Assert.Null(removal.ProposedCountryCode);
        Assert.Null(removal.ProposedTaxNumber);

        var lone = NewRequest("DE", null, "  ", "  ");
        Assert.True(lone.IsRemoval);
        Assert.Null(lone.CurrentTaxNumber);

        // KIM-D77: the number of the proposed country may be unknown; dropping a stored number is a change too.
        var unknownNumber = NewRequest("DE", "DE123456789", "DE", null);
        Assert.False(unknownNumber.IsRemoval);
        Assert.Equal("DE", unknownNumber.ProposedCountryCode);
        Assert.Null(unknownNumber.ProposedTaxNumber);
    }

    [Fact]
    public void A_request_without_a_stored_identity_or_repeating_it_or_without_a_reason_or_with_invalid_values_is_refused()
    {
        Assert.ThrowsAny<ArgumentException>(() => NewRequest(null, null, "FR", null));
        Assert.ThrowsAny<ArgumentException>(() => NewRequest("DE", "DE123456789", " de ", " DE123456789 "));
        Assert.ThrowsAny<ArgumentException>(() => NewRequest("DE", null, "DE", null));
        Assert.ThrowsAny<ArgumentException>(() => NewRequest("DE", null, "FR", null, reason: "   "));
        Assert.ThrowsAny<ArgumentException>(() => NewRequest("DE", null, "TR", null));
        Assert.ThrowsAny<ArgumentException>(() => NewRequest("DE", null, null, "FR123"));
        Assert.ThrowsAny<ArgumentException>(() => NewRequest("DE", null, "FR", "1111111111"));
        Assert.ThrowsAny<ArgumentException>(() => NewRequest(
            "DE", null, "FR", new string('9', Party.ForeignTaxNumberMaximumLength + 1)));
        Assert.Throws<ArgumentOutOfRangeException>(() => NewRequest("DE", null, "FR", null, partyVersion: 0));
        Assert.Throws<ArgumentException>(() => new PartyForeignTaxIdentityChangeRequest(
            Guid.Empty, Guid.NewGuid(), Guid.NewGuid(), "DE", null, "FR", null, 1, "Gerekçe", "maker", RequestedAt));
        Assert.Throws<ArgumentException>(() => new PartyForeignTaxIdentityChangeRequest(
            Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "DE", null, "FR", null, 1, "Gerekçe", "  ", RequestedAt));
    }

    [Fact]
    public void A_placeholder_stored_before_KIM_D77_is_taken_as_the_current_identity_but_never_proposed()
    {
        // The approved change or removal is how such a number leaves the card (its first entry is not direct either).
        var change = NewRequest("DE", " 1111111111 ", "DE", null);
        Assert.Equal("1111111111", change.CurrentTaxNumber);
        Assert.Null(change.ProposedTaxNumber);
        var removal = NewRequest("FR", "11111111111", null, null);
        Assert.True(removal.IsRemoval);
        Assert.Equal("11111111111", removal.CurrentTaxNumber);

        foreach (var placeholder in Party.TaxIdentityPlaceholders)
        {
            Assert.ThrowsAny<ArgumentException>(() => NewRequest("DE", "1111111111", "DE", placeholder));
        }

        // The stored identity still follows the database rules.
        Assert.ThrowsAny<ArgumentException>(() => NewRequest("TR", "1111111111", null, null));
        Assert.ThrowsAny<ArgumentException>(() => NewRequest(null, "1111111111", null, null));
    }

    [Fact]
    public void A_number_added_to_the_stored_lone_country_is_never_a_request_but_a_new_country_with_its_number_is()
    {
        // KIM-D84: the number of the stored lone country is its direct first entry (KIM-D78), whatever its spelling.
        Assert.ThrowsAny<ArgumentException>(() => NewRequest("DE", null, "DE", "DE123456789"));
        Assert.ThrowsAny<ArgumentException>(() => NewRequest(" de ", "  ", " DE ", " DE123456789 "));

        // Changing the country (with or without its number) and removing the identity stay requests.
        var otherCountry = NewRequest("DE", null, "FR", "FR12345678901");
        Assert.Equal("FR", otherCountry.ProposedCountryCode);
        Assert.Equal("FR12345678901", otherCountry.ProposedTaxNumber);
        Assert.True(NewRequest("DE", null, null, null).IsRemoval);

        // A stored number (a placeholder saved before KIM-D77 included) is replaced only by a request.
        Assert.Equal("DE987654321", NewRequest("DE", "DE123456789", "DE", "DE987654321").ProposedTaxNumber);
        Assert.Equal("DE123456789", NewRequest("DE", "1111111111", "DE", "DE123456789").ProposedTaxNumber);
    }

    [Fact]
    public void Another_person_approves_once_and_the_request_never_moves_again()
    {
        var request = NewRequest("DE", "DE123456789", "FR", null);
        var decidedAt = RequestedAt.AddHours(1);

        request.Approve("checker", "  Belge görüldü ", decidedAt);

        Assert.Equal(PartyForeignTaxIdentityChangeStatus.Approved, request.Status);
        Assert.Equal("checker", request.DecidedBy);
        Assert.Equal(decidedAt, request.DecidedAtUtc);
        Assert.Equal("Belge görüldü", request.DecisionNote);
        Assert.Equal(2, request.Version);
        Assert.Throws<InvalidOperationException>(() => request.Reject("other", null, decidedAt));
        Assert.Throws<InvalidOperationException>(() => request.Approve("other", null, decidedAt));
        Assert.Equal(PartyForeignTaxIdentityChangeStatus.Approved, request.Status);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_requester_cannot_decide_their_own_request(bool approve)
    {
        var request = NewRequest("DE", "DE123456789", null, null);

        Assert.True(request.IsRequestedBy("maker"));
        Assert.False(request.IsRequestedBy("MAKER"));
        Assert.Throws<InvalidOperationException>(() =>
        {
            if (approve)
            {
                request.Approve(" maker ", null, RequestedAt);
            }
            else
            {
                request.Reject("maker", null, RequestedAt);
            }
        });
        Assert.Equal(PartyForeignTaxIdentityChangeStatus.Pending, request.Status);
        Assert.Throws<ArgumentOutOfRangeException>(() => request.Reject(
            "checker", new string('n', PartyForeignTaxIdentityChangeRequest.NoteMaximumLength + 1), RequestedAt));
        request.Reject("checker", "   ", RequestedAt);
        Assert.Equal(PartyForeignTaxIdentityChangeStatus.Rejected, request.Status);
        Assert.Null(request.DecisionNote);
    }

    [Fact]
    public void The_party_takes_an_approved_change_or_removal_only_against_the_identity_it_was_made_on()
    {
        var party = new Party(Guid.NewGuid(), PartyCode.Parse("CAR-000061"), PartyKind.LegalEntity,
            "SENTETIK Degisen Yurt Disi Cari", foreignTaxCountryCode: "DE", foreignTaxNumber: "DE123456789");
        var version = party.Version;

        // Stale: the request was made against another identity.
        Assert.Throws<InvalidOperationException>(() => party.ApplyApprovedForeignTaxIdentityChange(
            "DE", "DE000000000", "FR", null, RequestedAt));
        Assert.Throws<InvalidOperationException>(() => party.ApplyApprovedForeignTaxIdentityChange(
            "AT", "DE123456789", "FR", null, RequestedAt));
        // Unchanged: the proposal repeats the stored identity.
        Assert.Throws<InvalidOperationException>(() => party.ApplyApprovedForeignTaxIdentityChange(
            "DE", "DE123456789", " de ", " DE123456789 ", RequestedAt));
        // Invalid proposal values never reach the party.
        Assert.ThrowsAny<ArgumentException>(() => party.ApplyApprovedForeignTaxIdentityChange(
            "DE", "DE123456789", "TR", null, RequestedAt));
        Assert.Equal(version, party.Version);
        Assert.Equal("DE", party.ForeignTaxCountryCode);

        party.ApplyApprovedForeignTaxIdentityChange("DE", "DE123456789", "fr", " FR12345678901 ", RequestedAt);
        Assert.Equal("FR", party.ForeignTaxCountryCode);
        Assert.Equal("FR12345678901", party.ForeignTaxNumber);
        Assert.Equal(version + 1, party.Version);

        // KIM-D80 removal: the party is left with no foreign identity (its first entry is direct again).
        party.ApplyApprovedForeignTaxIdentityChange("FR", "FR12345678901", null, null, RequestedAt);
        Assert.Null(party.ForeignTaxCountryCode);
        Assert.Null(party.ForeignTaxNumber);
        Assert.Equal(version + 2, party.Version);
        Assert.True(party.CanEnterForeignTaxIdentity("GB"));
    }

    [Fact]
    public void A_party_with_a_VKN_has_no_foreign_identity_to_change()
    {
        var party = new Party(Guid.NewGuid(), PartyCode.Parse("CAR-000062"), PartyKind.LegalEntity, "SENTETIK Yurt Ici Cari");
        party.EnterTaxIdentityNumber(TaxIdentityNumber.Parse("1234567890"), RequestedAt);
        var version = party.Version;

        var refused = Assert.Throws<InvalidOperationException>(() => party.ApplyApprovedForeignTaxIdentityChange(
            "DE", null, "FR", null, RequestedAt));
        Assert.Contains("tek tür", refused.Message, StringComparison.Ordinal);
        Assert.Equal(version, party.Version);
        Assert.Null(party.ForeignTaxCountryCode);
    }

    private static PartyForeignTaxIdentityChangeRequest NewRequest(
        string? currentCountry, string? currentNumber, string? proposedCountry, string? proposedNumber,
        string reason = " Yanlış ülke girilmiş ", long partyVersion = 3) =>
        new(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), currentCountry!, currentNumber, proposedCountry,
            proposedNumber, partyVersion, reason, " maker ", RequestedAt);
}
