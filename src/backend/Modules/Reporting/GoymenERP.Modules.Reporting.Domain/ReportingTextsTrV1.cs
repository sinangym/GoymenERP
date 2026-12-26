namespace GoymenERP.Modules.Reporting.Domain;

/// <summary>
/// Turkish user texts that leave the server inside an exported file (column headers, section names). The screen keeps its own
/// text file; these exist only because a downloaded file has no screen. Kept in one place so they can be localized.
/// </summary>
public static class ReportingTextsTrV1
{
    public static IReadOnlyDictionary<string, string> ColumnHeaders { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["labelCode"] = "Etiket",
        ["labelId"] = "Etiket kimliği",
        ["productId"] = "Ürün kimliği",
        ["locationId"] = "Lokasyon kimliği",
        ["heatNumber"] = "Döküm no",
        ["coilNumber"] = "Bobin no",
        ["physicalKg"] = "Fiziksel kg",
        ["entryDate"] = "Giriş tarihi",
        ["ageDays"] = "Yaş (gün)",
        ["bucket"] = "Yaş aralığı",
        ["orderNumber"] = "Sipariş no",
        ["orderId"] = "Sipariş kimliği",
        ["lineNumber"] = "Satır",
        ["customerId"] = "Müşteri kimliği",
        ["unitCode"] = "Birim",
        ["promisedDate"] = "Söz verilen termin",
        ["shippedByPromisedDate"] = "Termine kadar sevk",
        ["entryInherited"] = "Giriş tarihi devralındı",
        ["partyId"] = "Cari kimliği",
        ["companyAccountId"] = "Cari hesap kimliği",
        ["notDue"] = "Vadesi gelmemiş",
        ["dueToday"] = "Vadesi bugün",
        ["overdue1To30"] = "1-30 gün",
        ["overdue31To60"] = "31-60 gün",
        ["overdue61To90"] = "61-90 gün",
        ["overdue90Plus"] = "90+ gün",
        ["dueUnknown"] = "Vadesi bilinmeyen",
        ["total"] = "Toplam açık",
        ["itemCount"] = "Açık kalem",
        ["dishonouredInstrument"] = "Karşılıksız evrak",
        ["dishonouredAmount"] = "Karşılıksız evrak tutarı",
        ["orderedQuantity"] = "Sipariş miktarı",
        ["shippedQuantity"] = "Sevk miktarı",
        ["inFullDate"] = "Tam sevk tarihi",
        ["otif"] = "Zamanında ve tam",
        ["step"] = "Adım",
        ["occurredAt"] = "Zaman (UTC)",
        ["quantityKg"] = "Miktar kg",
        ["partyRole"] = "Taraf rolü",
        ["partyCode"] = "Cari kodu",
        ["partyName"] = "Cari unvanı",
        ["sourceKind"] = "Kaynak türü",
        ["sourceId"] = "Kaynak kimliği",
        ["documentDate"] = "Belge tarihi",
        ["documentKind"] = "Belge türü",
        ["documentNumber"] = "Belge no",
        ["direction"] = "Yön",
        ["initialAmount"] = "İlk tutar",
        ["outstandingAmount"] = "Açık tutar",
        ["status"] = "Durum",
        ["counterpartyCompanyId"] = "Karşı grup şirketi",
        ["currencyCode"] = "Para birimi",
        ["netAmount"] = "Net tutar",
        ["accountId"] = "Hesap kimliği",
        ["currencyId"] = "Para birimi kimliği",
        ["debit"] = "Borç",
        ["credit"] = "Alacak",
        ["balanceSide"] = "Bakiye yönü",
        ["balance"] = "Bakiye",
        // KLN-D126: the customer return report (the same texts as the Sales return list).
        ["customerDocumentNo"] = "Müşteri belge no",
        ["customerDocumentDate"] = "Müşteri belge tarihi",
        ["originalDocumentNo"] = "Asıl satış faturası",
        ["state"] = "Durum",
        ["lineTotalAmount"] = "İade toplamı",
        ["isShipmentLinked"] = "Sevkiyata bağlı",
        ["needsReview"] = "Kur farkı incelemesi gerekli",
        ["lineCount"] = "Satır",
        ["createdAt"] = "Oluşturulma (UTC)",
        ["customerReturnId"] = "İade kimliği",
        // YOL-D143: the party balance list.
        ["debitTotal"] = "Toplam borç",
        ["creditTotal"] = "Toplam alacak",
        ["tryEquivalent"] = "TL karşılığı",
        ["tryEquivalentSide"] = "TL karşılığı yönü",
        ["tryEquivalentState"] = "TL karşılığı durumu",
        ["tryRateDay"] = "Kur tarihi",
        ["calculation"] = "Hesaplama",
        // YOL-D144: the ready-stock report.
        ["rowKind"] = "Satır türü",
        ["allocated"] = "Tahsisli",
        ["allocatedKg"] = "Tahsisli kg",
        ["availableKg"] = "Kullanılabilir kg",
        ["blockedKg"] = "Bloklu kg",
        ["pieceState"] = "Adet bilgisi",
        ["physicalPieces"] = "Fiziksel adet",
        ["allocatedPieces"] = "Tahsisli adet",
        ["availablePieces"] = "Kullanılabilir adet",
        ["blockedPieces"] = "Bloklu adet",
        ["physicalQuantity"] = "Fiziksel miktar (birimiyle)",
        ["allocatedQuantity"] = "Tahsisli miktar (birimiyle)",
        ["availableQuantity"] = "Kullanılabilir miktar (birimiyle)",
        ["blockedQuantity"] = "Bloklu miktar (birimiyle)",
        ["demandKind"] = "Tahsis türü",
        ["salesOrderId"] = "Sipariş kimliği",
        ["salesOrderLineId"] = "Sipariş satırı kimliği",
        ["allocationId"] = "Tahsis kimliği",
        ["ownership"] = "Stok sahipliği",
        ["ownerKind"] = "Mal sahibi türü",
        ["ownerId"] = "Mal sahibi kimliği",
        ["ownerCode"] = "Mal sahibi kodu",
        ["ownerName"] = "Mal sahibi",
        ["availableState"] = "Kullanılabilir miktar durumu",
        // YOL-D143: the shipment report.
        ["orderDate"] = "Sipariş tarihi",
        ["requestedDeliveryDate"] = "İstenen teslim tarihi",
        ["productCode"] = "Ürün kodu",
        ["productName"] = "Ürün adı",
        ["remainingQuantity"] = "Kalan miktar",
        ["readyQuantities"] = "Hazır (tahsis)",
        ["readyAllocationCount"] = "Tahsis sayısı",
        ["readyState"] = "Hazır bilgisi",
        ["awaitingAcceptanceQuantity"] = "Müşteri onayı bekleyen miktar",
        ["completedWithinTolerance"] = "Tolerans içinde tamamlandı",
        ["measureState"] = "Ölçüm durumu",
        // YOL-D143: the dispatch sales/purchase/difference matrix.
        ["unitKind"] = "Birim türü",
        ["unitId"] = "Birim kimliği",
        ["salesQuantity"] = "Satış irsaliyesi miktarı",
        ["purchaseAcceptedQuantity"] = "Alış (mal kabul) miktarı",
        ["purchaseCorrectedQuantity"] = "Mal kabul düzeltmesi (geri alınan)",
        ["purchaseNetQuantity"] = "Net alış miktarı (iade düşülmüş)",
        // decision / 7875190992: returns in their own columns; the difference on the netted totals.
        ["customerReturnQuantity"] = "Müşteri iadesi miktarı",
        ["salesNetQuantity"] = "Net satış miktarı (iade düşülmüş)",
        ["supplierReturnQuantity"] = "Tedarikçiye iade miktarı",
        ["customerReturnLines"] = "Müşteri iadesi satırı",
        ["supplierReturnLines"] = "Tedarikçiye iade satırı",
        ["differenceQuantity"] = "Fark (Net alış − Net satış)",
        ["salesLines"] = "Satış irsaliyesi satırı",
        ["purchaseReceiptLines"] = "Mal kabul satırı",
        ["purchaseCorrectionLines"] = "Düzeltme satırı",
        ["salesRecordedKg"] = "Satış kayıtlı kg (brüt)",
        ["salesKgMissingLines"] = "Satış kg'si kayıtlı olmayan satır",
        ["purchaseRecordedKg"] = "Mal kabul kayıtlı kg (brüt)",
        ["purchaseKgMissingLines"] = "Mal kabul kg'si kayıtlı olmayan satır",
    };

    /// <summary>Source status labels; the same texts the report screen shows (reportingText.ts summaryLabels).</summary>
    public static IReadOnlyDictionary<string, string> SourceStatusLabels { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["windowFull"] = "İz sınırı doldu",
        ["productionStatus"] = "Üretim bilgisi",
        ["partyStatus"] = "Cari bilgisi",
        ["partyNameStatus"] = "Cari unvanı bilgisi",
        ["baseUnitPositionsNotAged"] = "Yaşlandırmaya dahil edilmeyen temel birimli (adet, metre vb.) stok pozisyonu",
    };

    private static readonly IReadOnlyDictionary<string, string> PartyBalanceSides = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["Debit"] = "Borç",
        ["Credit"] = "Alacak",
        ["Zero"] = "Sıfır",
    };

    /// <summary>
    /// The display texts of a report's wire enum cells (report id → column id → wire value → text), the same texts the report screen
    /// shows (reportingText.ts cellValueLabels). Only the exported file uses them; the run result keeps the owner's wire value for the
    /// screen to map. A value without a text is written as sent, as the screen shows it.
    /// </summary>
    public static IReadOnlyDictionary<string, IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>> CellValueLabels { get; } =
        new Dictionary<string, IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>>(StringComparer.Ordinal)
        {
            // KLN-D126: the Sales return states as the Sales return list shows them (customerReturnText.ts CUSTOMER_RETURN_STATE_TEXT).
            [ReportingCatalogV1.CustomerReturns] = new Dictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.Ordinal)
            {
                ["state"] = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["Draft"] = "Taslak",
                    ["PendingApproval"] = "Onay bekliyor",
                    ["Approved"] = "Onaylandı",
                    ["Finalized"] = "Kesinleşti",
                    ["Rejected"] = "Reddedildi",
                    ["Cancelled"] = "İptal edildi",
                    // KT-16 / YOL-D153: an approved return Finance permanently refused, closed in Sales.
                    ["FinanceRefusedClosed"] = "Finans reddetti, kapatıldı",
                },
            },
            // YOL-D143: the party balance list's sides and states, as the report screen shows them (reportingText.ts).
            [ReportingCatalogV1.PartyBalances] = new Dictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.Ordinal)
            {
                ["balanceSide"] = PartyBalanceSides,
                ["tryEquivalentSide"] = PartyBalanceSides,
                ["tryEquivalentState"] = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["Calculated"] = "Hesaplandı",
                    ["Unavailable"] = "Hesaplanamadı (kur tarihinde TCMB döviz satış kuru bulunamadı)",
                },
                ["calculation"] = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["Calculated"] = "Hesaplandı",
                    ["TooManyFacts"] = "Hesaplanamadı (hareket sayısı okuma sınırını aşıyor)",
                },
            },
            // YOL-D144: the ready-stock report's row kinds, piece states and allocation kinds, as the report screen shows them.
            [ReportingCatalogV1.ReadyStock] = new Dictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.Ordinal)
            {
                ["rowKind"] = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["Label"] = "Etiket",
                    ["BaseUnitLabel"] = "Temel birimli etiket",
                    ["Allocation"] = "Tahsis",
                },
                ["pieceState"] = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["NotTracked"] = "Adet izlenmiyor",
                    ["Tracked"] = "Adet izleniyor",
                    ["Incomplete"] = "Adet eksik (bir kısmı kayıtlı değil)",
                },
                ["demandKind"] = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["sales.order-line"] = "Satış siparişi",
                    ["sales.subcontract-service-order-line"] = "Fason hizmet siparişi",
                    ["manufacturing.plan-input"] = "Üretim planı girdisi",
                },
                // AG-038: own stock and customer / fason / emanet stock; the owner's kind.
                ["ownership"] = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["Own"] = "Kendi stoğumuz",
                    ["ThirdParty"] = "Müşteri / fason / emanet malı",
                },
                ["ownerKind"] = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["Company"] = "Şirket",
                    ["Counterparty"] = "Cari (müşteri / fason / emanet)",
                },
                // URT-D22: customer goods held for a sales order — the free quantity is not calculable.
                ["availableState"] = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["SalesAllocationOnThirdParty"] = "Hesaplanamadı: müşteri malına satış tahsisi var",
                },
            },
            // YOL-D143: the shipment report's allocation and measurement states, as the report screen shows them.
            [ReportingCatalogV1.Shipments] = new Dictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.Ordinal)
            {
                ["readyState"] = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["Allocated"] = "Tahsisli stok var",
                    ["None"] = "Tahsisli stok yok",
                    ["Unreadable"] = "Okunamadı (tahsis bilgisi alınamadı)",
                },
                ["measureState"] = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["Measured"] = "Ölçüldü",
                    ["PendingReapproval"] = "Ölçülemedi (revizyon karşılaştırılamıyor)",
                    ["TolerancePolicyUnavailable"] = "Ölçülemedi (teslim toleransı okunamadı)",
                    ["DeliveryAnswerInvalid"] = "Ölçülemedi (sevk bilgisi okunamadı)",
                },
            },
            // YOL-D143: the dispatch matrix's unit kinds, as the report screen shows them.
            [ReportingCatalogV1.DispatchDifference] = new Dictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.Ordinal)
            {
                ["unitKind"] = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["Kilogram"] = "KG",
                    ["Piece"] = "Adet",
                    ["Metre"] = "Metre",
                    ["Other"] = "Diğer birim",
                    // decision: the supplier returns without a quantity in their line's unit, in kilograms.
                    ["UnmeasuredSupplierReturn"] = "Birim miktarı olmayan tedarikçiye iade (kg)",
                },
            },
        };

    public const string SourceStatusTitle = "Kaynak durumu";

    public const string FlagTrue = "Evet";
    public const string FlagFalse = "Hayır";

    /// <summary>
    /// S17: "Hazır miktar tahsisin kendi birimiyle
    /// gösterilir; adet, metre ve kg ayrı kalır, birimler toplanmaz." The shipment report's "hazır" cell: each unit's quantity with
    /// its unit code, the units side by side (e.g. "250.5 kg · 12 adet") — listed, never added. The report screen shows this cell
    /// as the server sends it, so the export and the screen read the same text.
    /// </summary>
    public const string ReadyQuantitySeparator = " · ";

    /// <summary>One unit of the shipment report's "hazır" cell: the quantity text and the unit code.</summary>
    public static string ReadyQuantity(string quantity, string unitCode) => quantity + " " + unitCode;

    public static string Header(string columnId) => ColumnHeaders.TryGetValue(columnId, out var text) ? text : columnId;

    /// <summary>The exported text of one cell: the report's display text for a wire enum value, otherwise the value unchanged.</summary>
    public static string? CellValue(string reportId, string columnId, string? value) =>
        value is not null && CellValueLabels.TryGetValue(reportId, out var columns) && columns.TryGetValue(columnId, out var labels)
            && labels.TryGetValue(value, out var text)
            ? text
            : value;

    public static string SourceStatusLabel(string statusId) =>
        SourceStatusLabels.TryGetValue(statusId, out var text) ? text : statusId;
}
