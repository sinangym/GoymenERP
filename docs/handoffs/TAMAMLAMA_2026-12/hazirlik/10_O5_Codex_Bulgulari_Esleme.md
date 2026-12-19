# O-5 Codex bulgularının görev planına eşlenmesi (R5, 19 Aralık 2026)

> **R6 düzeltmesi (19 Aralık):** İlk rapor 3 P1, 6 P2, 2 öneri olarak düzeltildi; altı yeni bulgu ile toplam **5 P1, 10 P2, 2 öneri = 17 kimlik**. AG-058 kapsamı ayrı: 1.107 yöntem-yol çiftinin 179'u incelendi, 928'i kalan; 179'un 17'sinde etkin ekran bağlantısı teyit edilmedi (bu 17 bulgu kimliği değildir). A/B dal içerikleri tarihî kesime atfedilmez. Aşağıdaki "Karar bekliyor" ve "Ayrı görev önerisi" satırları R6 ile kapandı: AG-176 (`kartlar/AG-176.md`), AG-058-05 → AG-062, AG-058-07 → AG-034; ayrıntı `hazirlik/11`.

Kaynak: Codex statik inceleme, `claude/tren-13` @ 507943f12443005ab258921eb249856eb6a6723d (bugünkü tren head'i de bu SHA). Ağ kilidi doğrulanmadı. Yeni test, K3 incelemesi veya canlı kullanım onayı yok. Sayım geçici: özet P1 3 / P2 5 / öneri 2; ayrıntıda 11 kimlik (3 P1, 6 P2, 2 öneri). Codex açıklayana kadar kimlikler korunur; benzersiz hata veya yeni görev olarak toplanmaz. AG-058: 1.013 yol / 1.107 yöntem-yol; ayrıntılı 67 (liste teyit edilecek), kalan 1.040.

MRK eşleşmeleri önceki denetimle konu eşleşmesidir; aynı kök neden ayrıca doğrulanacak. Açık PR'daki değişiklik ana sürüme geçmiş sayılmaz.

| O-5 kimliği | Mevcut AG / MRK | Güncel dal ve SHA | Durum | Tek sorumlu (öneri) | Eksik kanıt | Sıradaki adım |
|---|---|---|---|---|---|---|
| AG-059-05 (P2; planda AG-007 P0) | AG-007 · FNS-D227/D229 | tren-13 507943f124; açık dalda düzeltme yok | Statik doğrulandı: `FinanceJournalSourceInboxV1.Subscriptions` (FinanceJournalSourceV1.cs 29–35) masraf reddi ters olayına abone değil; olay outbox'ta yayımlanıyor (TrainCompletionHostComposition.cs 96–104) | C (21 Ara) | Ret → karşı fiş önerisi; kapalı dönem; kesinti; aynı olayın tekrar tesliminde tek fiş (gerçek SQL) | C: tüketici + abonelik ihtiyacı (ortak dosya listesi). Kapsam ayrımı: AG-064 dağıtım (D, yalnız test), AG-007 karşı fiş (C), AG-067 müşteri iadesi fiş kaynağı (C); virman reddi #1441 sonrası |
| AG-059-01 (P1) | 71 görevde karşılık YOK · MRK-021 (P0), MRK-139 (P0) | tren-13 507943f124; açık PR/dalda bu dosyalara dokunan yok | Açık; kaynak dosyaları mevcut, satırlar teyit edilmedi | Karar bekliyor (Satış–Finans sınırı) | Kesintide ilk kabul kimliği ve ekonomik tarihin korunması; UTC/İstanbul gece yarısı; farklı içerik aynı anahtarla reddi; tek finansal etki + tek kesinleşmiş iade | Ayrı görev önerisi (aşağıda) |
| AG-059-02 (P1) | 71 görevde karşılık YOK · MRK-283 (P0) | tren-13 507943f124; **#1469 (taslak) PartyLedgerService.cs'i değiştiriyor** | Açık | Finans (açık kalem/ekstre); #1469 birleşene kadar PartyLedgerService'e başka yazan olmaz | 1.000 TL fatura, 300 TL iade → açık 700, ekstre 700, ilk fatura 1.000; kısmi/tam/aşan iade ve avans; taksit ikinci hareket üretmez; bakiye raporu | Ayrı görev önerisi; AG-067 bunu kapatmaz |
| AG-058-01 (P1) | 71 görevde karşılık YOK · MRK-049, MRK-136, MRK-302 | tren-13 507943f124; açık dalda yok | Açık; SalesInvoiceCalculator.cs 188–211'de son satır düzeltmesi ve işaret değişiminde inceleme işareti görüldü | Karar bekliyor (Satış hesaplayıcı + ön yüz sözleşmeleri) | Negatif kuruşta sunucu izin alanları, inceleme işareti, detay ekranı, muhasebe kabulü; ön yüzün yanıtı okuyamaması ayrı kabul maddesi; yeniden gönderim riski | Ayrı görev önerisi |
| AG-059-03 (P2) | MRK-133 (P0) | tren-13 507943f124 | Açık | — | ±0,04 / ±0,05 / ±0,06 TL karar tablosu | Size karar tablosu (sessiz sıfırlama yok) |
| AG-059-04 (P2) | AG-103 ile komşu | tren-13 507943f124 | Açık | — | Ekonomik 10 / vade 15 / kayıt 20 Aralık faturanın 18 Aralık raporu | Mevcut kararlarla karşılaştırma notu |
| AG-058-02 (P2) | — | tren-13 507943f124 | Açık | AG-058-01 ile aynı sahip | Kaybolan yanıtta aynı anahtar → PendingApproval/Approved; işlem kimliği, kullanıcı, şirket doğrulaması | AG-058-01 ile birlikte |
| AG-058-03 (P2) | — | tren-13 507943f124 | Açık | AG-058-01 ile aynı sahip | İade ekranı yayın koşulu ↔ sales.invoices.read; yetki genişletme ve grant yok | Asgari okuma ihtiyacı notu |
| AG-058-04 (P2) | AG-079/108/109/110 · SAT-D524 | A: claude/baglanti-talepler-20261220 @ 0d47a12842 | A çalışıyor | A | T−Ü, Ü−S, T−S ayrı; talep/tahsis ikinci kez düşülmez; yalnız Seçenek 3 | A'ya kabul ölçütü olarak iletildi |
| AG-059-06, AG-059-07 (öneri) | — | — | Öneri | — | — | Saklanır; hesap hatası ilan edilmez |

## Yanlış kapanış önlemleri
- AG-062: ekran ve API var; stoklu sevkte vade, fatura türü, grup anahtarı, taslak düğmesi ve isteğin kabulü ayrıca kanıtlanır.
- AG-034: cari ödeme hesabı IBAN değişikliği ≠ şirketin kendi banka hesabı IBAN değişikliği; ayrı kontrol.
- AG-081: kesin sevk iptali ≠ yükleme talimatı iptali ≠ irsaliye taslağı iptali; ayrı izlenir.
- AG-080: müşteri iadesi bulgularıyla kapatılmaz.
- B (AG-111/112/113): belge numarası, orijinal dekont ve fiilî baskı ayrı kanıt.

## Ayrı görev önerisi (karar değildir)
AG-059-01, AG-059-02 ve AG-058-01, önceki denetimde P0/P1 olan ve 71 zorunlu görevin hiçbirinde karşılığı olmayan konulardır. Bu yüzden ayrı bir "müşteri iadesi ve fatura kuruşu bütünlüğü" görevi önerilir. Sahiplik ve 71'e eklenip eklenmeyeceği kullanıcı kararıdır.
