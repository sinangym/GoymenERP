using System.Text.RegularExpressions;

namespace GoymenERP.Modules.Logistics.Domain.Loading;

public static class DispatchNoteTransportCodes
{
    public const string Empty = "logistics_dispatch_transport_empty";
    public const string PlateInvalid = "logistics_dispatch_transport_plate_invalid";
    public const string PhoneInvalid = "logistics_dispatch_transport_phone_invalid";
    public const string NationalIdInvalid = "logistics_dispatch_transport_national_id_invalid";
    public const string NameInvalid = "logistics_dispatch_transport_name_invalid";

    /// <summary>An identity number typed into a plate or a name, which are shown, printed and audited unmasked.</summary>
    public const string IdentityNumberInText = "logistics_dispatch_transport_identity_number_in_text";
}

public sealed class DispatchNoteTransportException(string field, string code) : Exception(code)
{
    public string Field { get; } = field;
    public string Code { get; } = code;
}

/// <summary>
/// LOJ-D31 / YOL-D271: the vehicle, driver and carrier of a sales dispatch note. No field is mandatory by itself (no decision
/// says so), but an empty record is refused. The phone and the TC identity number are shown masked only.
/// </summary>
public sealed partial record DispatchNoteTransport
{
    public const int PlateMaximumLength = 15;
    public const int NameMaximumLength = 200;
    public const int PhoneMaximumLength = 16;
    public const int NationalIdLength = 11;
    private const int VisibleTail = 4;

    private DispatchNoteTransport() { }

    public string? VehiclePlate { get; private init; }
    public string? TrailerPlate { get; private init; }
    public string? CarrierName { get; private init; }
    public string? DriverName { get; private init; }
    public string? DriverPhone { get; private init; }
    public string? DriverNationalId { get; private init; }

    /// <summary>A record prints every value by itself; the driver's data must not reach a log or an error text that way.</summary>
    public override string ToString() => nameof(DispatchNoteTransport);

    public static DispatchNoteTransport Create(string? vehiclePlate, string? trailerPlate, string? carrierName, string? driverName,
        string? driverPhone, string? driverNationalId)
    {
        var item = new DispatchNoteTransport
        {
            VehiclePlate = Plate(vehiclePlate, "vehiclePlate"),
            TrailerPlate = Plate(trailerPlate, "trailerPlate"),
            CarrierName = Name(carrierName, "carrierName"),
            DriverName = Name(driverName, "driverName"),
            DriverPhone = Phone(driverPhone),
            DriverNationalId = NationalId(driverNationalId),
        };
        return item == new DispatchNoteTransport()
            ? throw new DispatchNoteTransportException("vehiclePlate", DispatchNoteTransportCodes.Empty) : item;
    }

    /// <summary>Everything but the last four characters is hidden (EK-44/SY-08).</summary>
    public static string? Mask(string? value) => value is null ? null
        : value.Length <= VisibleTail ? new string('*', value.Length)
        : new string('*', value.Length - VisibleTail) + value[^VisibleTail..];

    private static string? Plate(string? value, string field)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var plate = value.Replace(" ", "", StringComparison.Ordinal).Replace("-", "", StringComparison.Ordinal).ToUpperInvariant();
        RefuseIdentityNumber(plate, field);
        return PlatePattern().IsMatch(plate) ? plate : throw new DispatchNoteTransportException(field, DispatchNoteTransportCodes.PlateInvalid);
    }

    private static string? Name(string? value, string field)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var name = value.Trim();
        RefuseIdentityNumber(name, field);
        return name.Length <= NameMaximumLength && !name.Any(char.IsControl)
            ? name : throw new DispatchNoteTransportException(field, DispatchNoteTransportCodes.NameInvalid);
    }

    private static void RefuseIdentityNumber(string text, string field)
    {
        if (ElevenDigits().IsMatch(text)) throw new DispatchNoteTransportException(field, DispatchNoteTransportCodes.IdentityNumberInText);
    }

    private static string? Phone(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var phone = PhoneSeparators().Replace(value, "");
        return PhonePattern().IsMatch(phone)
            ? phone : throw new DispatchNoteTransportException("driverPhone", DispatchNoteTransportCodes.PhoneInvalid);
    }

    private static string? NationalId(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var id = value.Trim();
        return IsNationalId(id) ? id : throw new DispatchNoteTransportException("driverNationalId", DispatchNoteTransportCodes.NationalIdInvalid);
    }

    /// <summary>Eleven digits, no leading zero, both official check digits.</summary>
    private static bool IsNationalId(string id)
    {
        if (id.Length != NationalIdLength || id[0] == '0' || !id.All(char.IsAsciiDigit)) return false;
        var d = id.Select(c => c - '0').ToArray();
        var odd = d[0] + d[2] + d[4] + d[6] + d[8];
        var even = d[1] + d[3] + d[5] + d[7];
        return ((odd * 7 - even) % 10 + 10) % 10 == d[9] && d.Take(10).Sum() % 10 == d[10];
    }

    /// <summary>Exactly eleven digits, also when spaced or dotted; a ten digit company tax number passes.</summary>
    [GeneratedRegex(@"(?<!\d)\d(?:[\s.\-/]*\d){10}(?![\s.\-/]*\d)", RegexOptions.CultureInvariant)]
    private static partial Regex ElevenDigits();

    [GeneratedRegex("^[A-Z0-9]{2,15}$", RegexOptions.CultureInvariant)]
    private static partial Regex PlatePattern();

    [GeneratedRegex(@"^\+?[0-9]{7,15}$", RegexOptions.CultureInvariant)]
    private static partial Regex PhonePattern();

    [GeneratedRegex(@"[\s().-]", RegexOptions.CultureInvariant)]
    private static partial Regex PhoneSeparators();
}
