using System.Globalization;
using GoymenERP.DocumentGeneration.Pdf;
using GoymenERP.Modules.Finance.Contracts;
using Microsoft.Extensions.Localization;

namespace GoymenERP.Api.FinanceRuntime;

/// <summary>
/// H-4: the customer cheque / note portfolio slip ("Çek Giriş Bordrosu" / "Çek Çıkış Bordrosu") as a PDF. Every value is
/// the Finance read's own: the recorded instrument facts, the movement and its date, the owners' display names and the
/// server's footer per currency. The composer formats dates for reading and prints amounts verbatim; it adds, rounds or
/// converts nothing. An amount the reader may not see is printed as withheld, never as a number.
/// </summary>
public sealed class CustomerInstrumentSlipPdfComposer(IStringLocalizer<CustomerInstrumentSlipPdfComposer> texts)
{
    private const string DisplayDate = "dd.MM.yyyy";

    public DocumentPdfRequest Compose(CustomerInstrumentSlipView slip, IReadOnlyDictionary<Guid, string> currencyCodes)
    {
        ArgumentNullException.ThrowIfNull(slip);
        ArgumentNullException.ThrowIfNull(currencyCodes);
        if (slip.CompanyId == Guid.Empty || !CustomerInstrumentListRules.IsValid(
                new CustomerInstrumentSlipRequest(slip.Direction, slip.From, slip.To)))
        {
            throw new InvalidOperationException("The customer instrument slip cannot be printed faithfully.");
        }

        var entry = slip.Direction == CustomerInstrumentSlipDirection.Entry;
        var rows = slip.Lines.Select((line, index) => (IReadOnlyList<string>)
        [
            (index + 1).ToString(CultureInfo.InvariantCulture),
            line.OccurredOn.ToString(DisplayDate, CultureInfo.InvariantCulture),
            T(entry ? "MovementReceived" : "Movement" + line.Movement),
            T("Kind" + line.Kind),
            line.SerialNumber,
            line.Drawer,
            Bank(line),
            line.DueOn.ToString(DisplayDate, CultureInfo.InvariantCulture),
            line.CustomerName ?? T("NotDisclosed"),
            line.CounterpartyName ?? T("NotDisclosed"),
            Amount(line.Amount),
            Currency(line.CurrencyId, currencyCodes),
        ]).ToArray();
        var totals = slip.Totals.Select(total => (IReadOnlyList<string>)
        [
            Currency(total.CurrencyId, currencyCodes),
            total.Count.ToString(CultureInfo.InvariantCulture),
            Amount(total.Amount),
        ]).ToArray();
        var range = $"{slip.From.ToString(DisplayDate, CultureInfo.InvariantCulture)} – {slip.To.ToString(DisplayDate, CultureInfo.InvariantCulture)}";
        var blocks = new List<DocumentPdfBlock>
        {
            new DocumentPdfFields([new(T("Range"), range), new(T("LineCount"), slip.Lines.Count.ToString(CultureInfo.InvariantCulture))]),
        };
        if (rows.Length == 0)
        {
            blocks.Add(new DocumentPdfParagraph(T("Empty")));
        }
        else
        {
            blocks.Add(new DocumentPdfTable(
            [
                new(T("Line"), .45), new(T("Date"), .9), new(T("Movement"), 1.1), new(T("Kind"), .7), new(T("Serial"), 1),
                new(T("Drawer"), 1.4), new(T("Bank"), 1.3), new(T("DueOn"), .9), new(T("Customer"), 1.5),
                new(T(entry ? "ReceivedFrom" : "GivenTo"), 1.5), new(T("Amount"), 1.1, DocumentPdfAlignment.End),
                new(T("Currency"), .6),
            ], rows));
            blocks.Add(new DocumentPdfHeading(T("TotalsHeading")));
            blocks.Add(new DocumentPdfTable(
            [
                new(T("Currency"), 1), new(T("Count"), 1, DocumentPdfAlignment.End),
                new(T("TotalAmount"), 2, DocumentPdfAlignment.End),
            ], totals));
        }

        var title = T(entry ? "TitleEntry" : "TitleExit");
        return new DocumentPdfRequest(Guid.NewGuid(),
            new PdfDocumentFileNameParts(T(entry ? "FilePrefixEntry" : "FilePrefixExit"),
                $"{slip.From.ToString("yyyyMMdd", CultureInfo.InvariantCulture)}-{slip.To.ToString("yyyyMMdd", CultureInfo.InvariantCulture)}",
                T("FileCounterparty"), slip.To, 1, T("FileStatus")),
            title, blocks, T("Footer"), T("Page"));
    }

    private string Bank(CustomerInstrumentSlipLine line)
    {
        var parts = new[] { line.BankName, line.BranchName }.Where(part => !string.IsNullOrWhiteSpace(part)).ToArray();
        return parts.Length == 0 ? T("None") : string.Join(" / ", parts);
    }

    private string Amount(AmountView amount) =>
        amount is { Disclosure: AmountDisclosure.Visible, Money: { } money } ? money.Amount : T("AmountWithheld");

    private static string Currency(Guid currencyId, IReadOnlyDictionary<Guid, string> codes) =>
        codes.TryGetValue(currencyId, out var code) ? code : currencyId.ToString("D");

    private string T(string key)
    {
        var text = texts[key];
        return text.ResourceNotFound || string.IsNullOrWhiteSpace(text.Value)
            ? throw new InvalidOperationException("A customer instrument slip PDF resource is missing.")
            : text.Value;
    }
}
