using GoymenERP.Modules.Logistics.Application.Contracts;
using GoymenERP.Modules.Logistics.Domain.Loading;

namespace GoymenERP.Logistics.UnitTests;

public sealed class DispatchNoteTransportTests
{
    [Fact]
    public void Values_are_stored_in_one_form_and_blanks_are_nothing()
    {
        var item = DispatchNoteTransport.Create(" 34 abc-123 ", " ", " SENTETIK Nakliyat ", null, "+90 (532) 000-12.34", "10000000146");

        Assert.Equal(("34ABC123", null, "SENTETIK Nakliyat", null, "+905320001234", "10000000146"), (item.VehiclePlate, item.TrailerPlate,
            item.CarrierName, item.DriverName, item.DriverPhone, item.DriverNationalId));
    }

    [Theory]
    [InlineData(null, null, null, DispatchNoteTransportCodes.Empty)]
    [InlineData("34ABC!", null, null, DispatchNoteTransportCodes.PlateInvalid)]
    [InlineData("3", null, null, DispatchNoteTransportCodes.PlateInvalid)]
    [InlineData(null, "12345", null, DispatchNoteTransportCodes.PhoneInvalid)]
    [InlineData(null, "0532abc1234", null, DispatchNoteTransportCodes.PhoneInvalid)]
    [InlineData(null, null, "10000000147", DispatchNoteTransportCodes.NationalIdInvalid)]
    [InlineData(null, null, "10000000156", DispatchNoteTransportCodes.NationalIdInvalid)]
    [InlineData(null, null, "00000000000", DispatchNoteTransportCodes.NationalIdInvalid)]
    [InlineData(null, null, "1000000014", DispatchNoteTransportCodes.NationalIdInvalid)]
    public void A_wrong_value_is_refused_with_its_own_code(string? plate, string? phone, string? nationalId, string code) =>
        Assert.Equal(code, Assert.Throws<DispatchNoteTransportException>(() =>
            DispatchNoteTransport.Create(plate, null, null, null, phone, nationalId)).Code);

    [Theory]
    [InlineData("SENTETIK Nakliyat 10000000146", true)]
    [InlineData("TC:100 000 001-46", true)]
    [InlineData("SENTETIK Nakliyat VKN 1234567890", false)]
    [InlineData("SENTETIK 24 Nakliyat 123456789012", false)]
    public void An_identity_number_is_refused_in_every_field_that_is_shown_unmasked(string text, bool refused)
    {
        foreach (var create in new Func<DispatchNoteTransport>[] { () => DispatchNoteTransport.Create(null, null, text, null, null, null),
            () => DispatchNoteTransport.Create(null, null, null, text, null, null) })
        {
            if (refused) Assert.Equal(DispatchNoteTransportCodes.IdentityNumberInText, Assert.Throws<DispatchNoteTransportException>(create).Code);
            else Assert.NotNull(create());
        }

        var plate = Assert.Throws<DispatchNoteTransportException>(() =>
            DispatchNoteTransport.Create("34ABC123", "10000000146", null, null, null, null));
        Assert.Equal(("trailerPlate", DispatchNoteTransportCodes.IdentityNumberInText), (plate.Field, plate.Code));
    }

    [Fact]
    public void Printing_an_object_into_a_log_or_error_never_shows_the_driver()
    {
        var item = DispatchNoteTransport.Create("34ABC123", null, null, "SENTETIK Sofor", "05320001234", "10000000146");
        object[] printed = [item, new RecordDispatchTransportV1("0", DriverName: "SENTETIK Sofor", DriverPhone: "05320001234", DriverNationalId: "10000000146"),
            new DispatchTransportRecordV1(Guid.NewGuid(), Guid.NewGuid(), 1, item, "SENTETIK", DateTimeOffset.UnixEpoch, "hash", "correlation")];

        Assert.All(printed, value => Assert.All(new[] { "10000000146", "05320001234", "Sofor" },
            hidden => Assert.DoesNotContain(hidden, value.ToString(), StringComparison.Ordinal)));
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("1234", "****")]
    [InlineData("10000000146", "*******0146")]
    public void Only_the_last_four_characters_stay_visible(string? value, string? masked) =>
        Assert.Equal(masked, DispatchNoteTransport.Mask(value));
}
