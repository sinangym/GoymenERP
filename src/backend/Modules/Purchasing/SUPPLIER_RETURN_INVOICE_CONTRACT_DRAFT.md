# AG-080 — Tedarikçi iade faturası: olay sözleşmesi (TASLAK, onay bekler)

Dayanak: SINAN_KARARLARI_2026-10-21 No 20, 36, 37 · DEC-FIN-003/004 · SAT-D392/D393 · SAT-D441/D451/D453/D461 · R6 (fazla ödeme engeli).
Bu belge kod, migration, izin veya hesap eşlemesi açmaz. "SORU" işaretli satırlar karar değildir.

## 1. Kim neyi bir kez yazar

| Olgu | Tek yazar | Kayıt |
|---|---|---|
| Fiziksel çıkış | Stok (`PurchaseSupplierReturnHost` işlemi, **değişmez**) | `inventory.supplier-return-exit.recorded.v1` |
| Sipariş kabul kalanının yeniden açılması | Satın alma, fiziksel iade anında (`ReplacementExpected` + `UndoQuantity`, **var**) | Kabul düzeltmesi. İade faturası bunu **tekrar açmaz** |
| İade faturası (mali belge) | Satın alma | `purchasing.supplier-return-invoice.finalized.v1` (**yeni**) |
| Açık borç azalışı / tedarikçiden alacak | Finans | Kabul kimliği = `ReturnInvoiceId` |
| Fiş | Muhasebe (C) | Kaynak kimliği = `ReturnInvoiceId` + `Version` |

İade faturası stok komutu çağırmaz; var olan `Recorded` fiziksel iade satırlarına bağlanır. Bir fiziksel iade payı yalnız bir geçerli belgede
yer alır (veritabanında tekil).

## 2. Belgenin durumları

`Draft → Approved → Finalized (FinancePending) → FinanceAccepted`; `Draft/Approved → Cancelled` (gerekçeli, silme yok).

- Hazırlayan onaylayamaz. Fiziksel iade tek başına mali onay değildir.
- `Finalized` için resmî belge no/ETTN ve tarihi gerekir: ERP resmî faturayı kesmez (DEC-FIN-003).
- Olay, kesinleşmeyle **aynı işlemde** outbox'a yazılır. Finans çağrısı ayrı adımdır ve cevap alınana kadar aynı kimlikle tekrarlanır
  (alış faturasındaki `FinancePending` deseni).

## 3. Olay: `purchasing.supplier-return-invoice.finalized.v1` (kaynak `purchasing`, şema 1)

| Alan | Tür | Anlam |
|---|---|---|
| `ReturnInvoiceId`, `Version`, `CompanyId` | Guid, long, Guid | Belge ve dondurulmuş sürüm |
| `FinanceAcceptanceId` | Guid | = `ReturnInvoiceId`; Finans'ın tekillik anahtarı |
| `OriginalInvoiceId`, `OriginalInvoiceVersion`, `OriginalAdmissionId` | Guid, long, Guid | Zorunlu; yalnız `FinanceAccepted` alış faturası |
| `PartyId`, `CompanyAccountId`, `CurrencyId`, `FunctionalCurrencyId` | Guid | Orijinal faturadan kopya |
| `Rate` | decimal? | Orijinal faturanın dondurulmuş kuru; TL'de yok |
| `OriginalInvoiceDate` | date | Orijinal faturanın tarihi |
| `Net`, `Vat`, `Withholding`, `VatToCorrect`, `Payable` | decimal | Artı değerler; yönü olay türü söyler. `Payable = Net + Vat − Withholding` |
| `FunctionalNet/Vat/Withholding/VatToCorrect/Payable` | decimal? | Yalnız dövizli belgede |
| `OfficialDocumentNo`, `OfficialDocumentDate`, `Ettn` | string, date, Guid? | İade faturasının kendi kimliği |
| `PreparedBy`, `ApprovedBy`, `FinalizedBy`, `FinalizedAtUtc` | string, zaman | İzlenebilirlik |
| `Lines[]` | liste | aşağıda |

Satır: `LineId`, `LineNo`, `OriginalInvoiceLineId`, `ProductId`, `UnitId`, `ItemType`, `LinePurpose`, `Quantity` (alış birimi), `VatPercent`,
`Net/Vat/Withholding/VatToCorrect`, fonksiyonel karşılıkları, `PriceBasis` (`OriginalInvoiceLine` | `SelectedOrderNetPrice`) ve
`Sources[]`: `SupplierReturnId`, `SupplierReturnLineId`, `GoodsAcceptanceId`, `OrderId`, `OrderLineId`, `InventoryMovementId`, `Quantity`, `QuantityKg`.

**Olayda hesap kodu yoktur.** Tüketici tutarı yeniden hesaplamaz. Eşleme eksikse fiş "muhasebeleşmeyi bekliyor" kalır; tahmini veya kısmi fiş yok.
Stok çıkış tutarı olayda yoktur (Stok olayındadır); SAT-D371/D461 fark reddi aynen sürer.

## 4. Finans portu (sahibi Finans; öneri)

`FinanceInvoiceAcceptanceV2`'ye yeni tür: `SupplierReturn = 2`. Alanları yeterli; yön `Payable`, taksit seçimi `Allocations` ile gelir.
Sonuçtaki `AdvanceAmount` burada **tedarikçiden alacaktır**. Orijinal kalem değiştirilmez, silinmez; ayrı ters kalem yazılır.

## 5. Bekleyen iade okuma portu (yazan Satın alma, okuyan Finans)

`IPurchaseSupplierReturnPendingReadPortV1.ReadAsync(companyId, invoiceIds)` → fatura başına `PendingPayable`, `CurrencyId`, `Version`, `Returns[]`.

- `PendingPayable` = faturalanmış mal için `Recorded` fiziksel iadelerin tutarı − Finans'ın kabul ettiği iade tutarı. Tek hesaplayıcı kullanılır.
- Ödenebilir üst sınır = açık borç − `PendingPayable`, sıfırın altına inmez. Finans bunu ödeme onayında **ve** kesin kayıtta yeniden okur.
- Okunamazsa ilgili faturanın ödemesi durur (kapalı hata). Başka faturalar kilitlenmez.
- Bir kabul birden çok faturaya bölünmüşse kaynak fatura seçilene kadar tutar aday faturalar üzerinde **ortak** bekler; sunucu fatura seçmez.
- İade faturası taslağının iptali beklemeyi kaldırmaz: mal çıkmıştır. Maliyet istisnası reddedilen iadede mal çıkmadığı için bekleyen 0'dır.
- Mal faturalanmadan iade edildiyse iade faturası yoktur; sonraki alış faturası eşlemesi net kabul miktarını zaten kullanır.

## 6. Örnek: 10 t × 40,00 TL/kg, %20 KDV → 480.000 TL; 2 t iade → 96.000 TL (net 80.000 + KDV 16.000)

| Durum | Açık borç | Kabulden önce ödenebilir | Kabulden sonra açık borç | Tedarikçiden alacak |
|---|---|---|---|---|
| Ödenmemiş | 480.000 | 384.000 | 384.000 | 0 |
| Kısmen ödenmiş (300.000) | 180.000 | 84.000 | 84.000 | 0 |
| Kısmen ödenmiş (430.000) | 50.000 | 0 | 0 | 46.000 |
| Tamamen ödenmiş | 0 | 0 | 0 | 96.000 |
| Aynı anahtarla tekrar | — | — | İlk cevap döner | İlk cevap döner |
| Yeni anahtar, aynı fiziksel iade payı | — | — | Ret; ikinci belge/olay yok | — |
| Kesinleşti, Finans çağrısı kesildi | 480.000 | 384.000 | Aynı kimlikle tekrar → 384.000 | 0 |

Hepsinde stok toplamı −2.000 kg (tek hareket), en çok bir fiş, fazla ödeme yok. Alacağın mahsubu veya tahsili bu sözleşmenin dışındadır.

## 7. Tutar kuralı (Q-20261222-06, 22 Aralık 2026)

- Tutar orijinal fatura satırından bileşen bazında oranlanır, iki haneye yuvarlanır; satırın son iadesi kalanı alır. Elle tutar girilmez.
- `Vat` hesaplanan toplam vergi, `VatToCorrect` tevkif edilmeyen kısmıdır; yalnız o düzeltilir. Örnek: 100.000, %20, 5/10, %20 iade →
  20.000 / 4.000 / 2.000, cari 22.000.
- Bir bileşen orijinali aşarsa belge incelemede bekler. Resmî belge satırı uyuşmazsa kesinleşmez; fark gerekçesiyle kaydedilir.
- `OriginalInvoiceVersion`, Finans'ın kabul ettiği kesinleşme sürümüdür; faturanın sonraki sürümü değildir.
- Miktar iadesi (SAT-D441) seçilen siparişin fiyatını kullanır (SAT-D451); hangi kuralın geçerli olduğu netleşene kadar incelemede bekler.

## 8. Sıra ve ortak dosya ihtiyacı

1. G: olay kayıtları, okuma portu arayüzü (bu sözleşme) → 2. C: fiş tüketicisi; Finans: `SupplierReturn` türü ve ödeme sınırı (paralel olabilir)
→ 3. G: belge, hesaplayıcı, saklama, uçlar, host.

- Migration (yazılmadı): `Purchasing.Infrastructure/Persistence/Migrations/<zaman>_AddSupplierReturnInvoices.cs`, `.Designer.cs`,
  `PurchasingDbContextModelSnapshot.cs`; yeni `PurchasingDbContext.SupplierReturnInvoices.cs`, `PurchaseSupplierReturnInvoiceRows.cs`,
  `PurchaseSupplierReturnInvoiceStore.cs`. Üç yeni tablo: belge, fiziksel iade payı bağı (tekil), deneme kaydı.
- Koordinatör: `ErpPermissions.cs` ve manifest (hazırla / onayla / kesinleştir adları; grant yok), Program.cs, OpenAPI, KAPSAM, recovery ve
  mimari pinler, `tools/relational_inventory/purchasing.txt`.
