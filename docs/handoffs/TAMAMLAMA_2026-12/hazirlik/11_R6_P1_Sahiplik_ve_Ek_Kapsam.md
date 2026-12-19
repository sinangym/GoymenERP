# R6 — Beş P1'in sahibi, kanıtı ve tek ek kapsam önerisi (19 Aralık 2026)

Kaynak kesim: `claude/tren-13` @ 507943f12443005ab258921eb249856eb6a6723d. Dosyaların varlığı bu commit'te doğrulandı; satır içerikleri yalnız belirtilen yerlerde okundu. Hiçbir şey derlenmedi veya çalıştırılmadı.

## Codex kaydı (düzeltilmiş)
- İlk rapor: 3 P1, 6 P2, 2 öneri. Altı yeni bulgu ile toplam **5 P1, 10 P2, 2 öneri = 17 kimlik**.
- AG-058 kapsamı ayrı sayılır: 1.107 yöntem-yol çiftinin 179'u incelendi, 928'i kalan; 179'un 17'sinde etkin ekran bağlantısı teyit edilmedi. Bu 17, bulgu kimliği değildir.

## Beş P1
| P1 | Görev | Tek sahip | MRK | Kapanış kanıtı (özet) |
|---|---|---|---|---|
| AG-059-01 | AG-176.1 | E + Finans dosya sahibi (FinanceInvoiceAcceptance*) | 021, 139 | 6 senaryo: aynı gün tekrar, 23:59→00:01, UTC≠İstanbul günü, taksitli kısmi, paralel, değişmiş içerik reddi; tek finansal etki |
| AG-059-02 | AG-176.2 | Finans dosya sahibi (#1469 sonrası) | 283 | 1.000/300 → açık 700, ekstre 700; 800 tahsilde açık 0 + 100 müşteri lehine; çift sayım yok |
| AG-058-01 | AG-176.3 | E | 049, 136, 302 | −0,01 TL iki alanda; sunucu, ekran ve muhasebe kabulü ayrı |
| AG-058-05 | AG-062 | E | 132, 229 | `SalesDispatchReadService.cs` 286–287'de null bırakılan vade ve fatura türünün gerçek kaynağı; farklı vade ve uyumsuz tür ayrı grup; eksik veride açık neden; taslak düğmesi + doğru pay + sunucu kabulü birlikte; aynı pay iki kez faturalanamaz; hizmet faturası yolu kapatmaz |
| AG-058-07 | AG-034 | D | 072 | KIM-D64 + CARI-DEC-004; eski tek kişi notu karar geçmişinde açıklanır; ekle/değiştir/pasifleştir ayrı kişinin onayını bekler; hazırlayan onaylayamaz; onaysız IBAN ödeme önerisinde kullanılamaz; önceki öneriler işlenmeden yeniden kontrol; şirketin kendi banka hesabı ayrı süreç; otomatik grant yok |

## Dosya listesi ve tek dosya sahipleri
| Dosya | Tek sahip | Çakışma kontrolü (ls-remote + açık PR dosya listesi, 19 Aralık) |
|---|---|---|
| Sales.Infrastructure `SalesCustomerReturnService.cs` | E | A'da yok; açık PR'larda yok |
| Sales `SalesCustomerReturnCalculator.cs` | E | yok |
| Sales `SalesInvoiceCalculator.cs` (188–211 son satır düzeltmesi) | E | yok |
| Sales.Application `SalesDispatchReadService.cs` (286–287) | E (AG-062) | yok |
| web `src/sales/invoiceFinalizationContract.ts` (+ test) | E | yok |
| web `src/sales/customerReturnContract.ts`, `src/logistics/customerReturnContract.ts` | E | yok |
| Api `Shell/FinanceInvoiceAcceptanceHost.cs` | E (yalnız AG-176.1 için) | açık PR'da yok; Shell klasörü F yığınıyla (#1451/#1453) ortak alan, dokunmadan önce yeniden kontrol |
| Finance `FinanceInvoiceAcceptanceService.cs` | Finans dosya sahibi; E değişikliği bu sahiple | yok |
| Finance `PartyLedgerService.cs` | Finans dosya sahibi, **#1469 çözülene kadar yazan yok** | **#1469** dosyayı ve iki testini değiştiriyor |
| Finance `FinanceOpenItemReadService.EconomicDate.cs`, `FinanceOpenItem*` | Finans dosya sahibi | yok |
| Platform/cari IBAN dosyaları (AG-034) | D | AG-034 kartındaki kapsam |

**A'nın Satış alanı ↔ E:** A'nın dalı (`claude/baglanti-talepler-20261220` @ e8433d47b0) Sales içinde yalnız ContractCommitment/ShipmentRequest dosyalarına, `SalesDbContext.cs`'e ve `Api/Endpoints/SalesEndpoints.cs`'te iki Map satırına dokunuyor. Yukarıdaki E dosyalarının hiçbirine dokunmuyor. Ortak nokta: `SalesDbContext.cs` (A) ve trende tek seferde yenilenecek Sales pin'leri; E yeni Sales migration'ı yazmaz.

**Finans ↔ #1469:** `PartyLedgerService.cs` ve testleri yalnız #1469'da. AG-176.2 #1469 birleşene veya kapanana kadar bekler.

## Tek ek kapsam önerisi (onay bekler; oturumlara iletilmedi)
1. E'nin bugünkü sınırına şu dosyaların eklenmesi: `SalesCustomerReturnService.cs`, `SalesCustomerReturnCalculator.cs`, `SalesInvoiceCalculator.cs`, `SalesDispatchReadService.cs`, `src/sales/invoiceFinalizationContract.ts`, `src/sales/customerReturnContract.ts`, `src/logistics/customerReturnContract.ts`, `Api/Shell/FinanceInvoiceAcceptanceHost.cs`.
2. Finans dosya sahibinin `FinanceInvoiceAcceptanceService.cs`, `FinanceOpenItem*`, `PartyLedgerService.cs` (yalnız #1469 sonrası) için tek yazar olması.
3. Ortak kayıt ihtiyaçları ayrı listede kalır (izin adları, OpenAPI, KAPSAM.csv, parmak izleri, envanterler); oturumlar yazmaz.

Bu öneri test, derleme, PR, CI veya migration yetkisi içermez.
