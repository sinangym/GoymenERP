# Durum raporu — 20 Aralık 2026, ~15.30–17.30 UTC

Orchestration (ana koordinatör). Kod, test, push ve merge ben yapmadım; yalnız yönlendirme, doğrulama ve belge kaydı yaptım.

## 1. Son iki saatte verdiğin kararlar

| Saat (UTC) | Karar |
|---|---|
| ~15.15 | Onaylayan, masraf beyanının satırlarını ve fişlerini salt okunur görür |
| ~15.15 | Mutabakat durdurma: faturalar Cari kapalıyken durur; değer yazan kur ve defter adımları durur; stokta değer değiştiren adımlar durur |
| ~17.40 | Banka/kasa ortak adımları birlikte durmaya devam eder |
| ~17.40 | Taslağa döndürmeyi yalnız beyan sahibi ve yönetici yapar |
| ~17.40 | Onaylarım'da tam ret nedeni canlıdan sonra |
| ~17.40 | F (#1450–#1455) 22 Aralık'ta açılır; işi İP-27 oturumu alıyor, yeni oturum açılmıyor |

## 2. İşlerin durumu

| İş | Son durum | İnceleme | Sıradaki |
|---|---|---|---|
| #1500 masraf beyanı | b023e087 push edildi | önceki baş iki tam inceleme. Rapor anında son belge farkının incelemesi bekleniyordu; 17.29'da iki DELTA-OK geldi (6431494166, 6431526343) | tren CI (5 RecordFirst kaydı trende çözülür) |
| #1503 masraf onayı | 4c167ae0 push edildi: taslağa döndürme, salt okunur görünüm, geçmişe dayalı dışlama, fiş kilidi | yeni baş için iki tam inceleme gerekli | inceleme |
| Masraf fiş dosyası okuma | tasarım onaylandı, ayrı dal | — | 21 Aralık gün sonuna kadar; olmazsa 3b'ye geçilir |
| #1502 otomatik durdurma | e75510a2 sabit | iki tam inceleme tamam | tren |
| Ret tutarsızlığı düzeltmesi (#1502'nin üstü) | yerel; düzeltme turunda | biri onay, biri tek orta bulgu (şema) | yeni baş iki inceleme |
| Durdurma kararlarının uygulanması (#1502'nin üstü) | yerel 9d917a25; çelişen 9 uç kodla çözüldü | iki tam inceleme sürüyor | — |
| Mikro eksik fiş ekranı (K1c) | yerel 8a1cb9e9; kodsuz fiş bekletme ve yeni migration | iki tam inceleme sürüyor | push öncesi bana yazılacak |
| Finans elle ödeme (#1501) | yerel cc4df497; iki fark incelemesi tamam | zincirin tamamı için tam inceleme yok | push kararı sende (soru 2) |

## 3. Sapmalar ve düzeltmeler

- Masraf oturumu iki kez onayım gelmeden push etti (16.17 ve 17.20). İkisi de kayda geçti; bundan sonraki push'lar onaya bağlı.
- Finans yamasının mesajla aktarımında içerik bozuldu. Kurtarma tarifi uygulandı; iki inceleyici yamayı uygulayıp çıkan kodu Finans'taki yerel kodla birebir eşleştirdi.
- Mikro aktarım oturumu PR açıp CI'ı iptal etmeyi önerdi; reddedildi.
- Oturumlar #1189'a senin adına satır yazılmasını iki kez istedi; reddedildi.
- Arşivlenen "Sayfalama ve GPT" oturumunda kayıp iş bulunmadı; işi main'de.

## 4. Senden beklenenler

### A. Seçenekli sorular (24)

Ayrıntı ve öneriler aşağıdaki tabloda. Bunları sırayla kartla soracağım.

| # | Konu | Kaynak | Öneri |
|---|---|---|---|
| 1 | tren-13 → main sırası; kalan PR'ların tren-14'e alınması; R10 onayının listeyle verilmesi | tren | K3 adayı → main; kalanlar tren-14; liste onayı |
| 2 | Finans cc4df497'nin #1501'e tek fast-forward push'la gönderilmesi | Finans | Evet; ardından zincirin tamamına iki tam inceleme |
| 3 | #1428 karar dizini için ai.knowledge.approve onayı | tren | main önce girer, onay sonra; AI yayını kapalı kalır |
| 4 | #1491 okuma izni: grant olmadan merge | tren, İP-27 | Grant olmadan merge |
| 5 | #1499: sahip değişince önceki fişler | mutabakat | Muhasebe tarihindeki sahip |
| 6 | #1499: ters fiş, asıl fiş Mikro'ya ulaşana kadar bekler | mutabakat | Bugünkü gibi bekler |
| 7 | #1499: fatura dışı fişte cari kaynağı | mutabakat | Kaynak belge + etkin paket; yoksa bekler |
| 8 | Tek Decide ucundaki retler grup kapalıyken durur | mutabakat | Böyle kalsın |
| 9 | ERP muhasebe fiş numarası biçimi (FNS-D239) | #1441 yazarı | Şirket + tür + yıl serisi |
| 10 | Hiç kesinleşmeyen asıl fişin reddi | #1441 yazarı | **Karar zaten var: FNS-D236** (SINAN_KARARLARI_2026-12-15_KASA_EK7.md, tren-13). Karşı olay asıl fiş kesinleşene kadar bekler; asıl fiş kesinleşince ters fiş önerisi kendiliğinden oluşup onaya düşer; ret yüzünden asıl taslak iptal edilmez. Oturumun "taslağı iptal et" önerisi bu kararı değiştirir. Soru listeden çıkarıldı; değiştirmek istenirse ayrı kartla sorulur. |
| 11 | Günlük kasa/banka raporunda kendi hesaplar arası virman | #1441 yazarı | Şirket toplamında netle, hesapta iki satır |
| 12 | Eski virmanlarda "Onay gerekmiyor" metni | #1441 yazarı | "Kural öncesi kayıt — onaylı sayılır" |
| 13 | Ürün belirleme artışına ayrı onay | A | Ayrı onay yok |
| 14 | Plan fazlasında revizyon geri çekme tabanı | A | Bugünkü gibi (yüklenen) |
| 15 | AG-058-41: kalan onayı gelecek tedarik ayırmasını bırakmıyor | A | Aynı işlemde bırak (yeni K3) |
| 16 | Bağlı pay azaltılırken açık talep kontrolü | A | Kural + satır kilidi (yeni K3) |
| 17 | Adet/metre tahsiste "hazır" bilgisi | UX | Tahsis biriminde göster (küçük K3) |
| 18 | Dilme planında net en revizyonu (AG-179) | UX | 4 Ocak için yeni plan açılır |
| 19 | Masraf beyanında ileri tarihli harcama | koordinatör | Yalnız bugün ve öncesi |
| 20 | Şirket kartı ekstre kuralı | koordinatör | Böyle kalsın; canlıdan sonra |
| 21 | Elle ödeme listesinde başlık "Giden banka ve kasa ödemeleri" | Finans | Değiştir |
| 22 | Dönem devri 600/500 farkının sentetik SQL ile kanıtlanması (AG-059-02) | Finans | #1469'dan sonra kanıtla |
| 23 | S-1a test rol paketi PR'ının EK6 beklenmeden açılması | SQL kapanışı | 21–22 Aralık'ta aç |
| 24 | Gerçek SQL kanıtı: izole ortam ya da tren CI | A | Tren CI |


### B. Dışarıda değerlendirmen gerekenler

1. **Rol ve yetki atamaları (grant).** Hiçbiri bir role verilmedi:
   - settings.transition-stop.manage
   - accounting.mikro-export.read/manage/owners.manage
   - accounting.subledger-reconciliation.manage
   - settings.cost-centers.manage
   - settings.fixed-asset-classes.manage
   - organization.fixed-assets.manage
   - organization.employees.manage
   - finance.expense-claims.*
   - finance.dbs.*
   - finance.company-cards.*
   - finance.manual-receipt.approve ve finance.cash-transfers.approve (öneri: Finans Müdürü)
   - sales.contracts.commitment.increase.approve (öneri: satış müdürü)
   - logistics.weighing-differences.read (öneri: kaydeden ve onaylayan roller)
   - printing.jobs.read/retry/reprint/confirm ve printing.documents.print-first (öneri: okuma ve teyit muhasebeye; tekrar baskı ve ilk baskı muhasebe sorumlusuna)
   - Masraf fiş dosyası için belge kasası okuma izni (onaylayan roller)
2. **Girilecek değerler:**
   - Kontrol hesabı → alt defter eşlemesi (hesap kodları mali müşavirden)
   - FNS-D136 fiş tutar limiti ve GM ikinci onay limiti
   - Para profilleri: demirbaş alışı, masraf beyanı
   - Masraf ikinci onay eşiği ve rolü (boşsa tek adım)
   - İş avansı limiti ve süresi (boşsa sınır yok)
3. **Belgeler ve dış kaynaklar:**
   - Mikro örnek dosyası (sentetik). Gelmezse dosya yazıcısı kesime yetişmez.
   - AI sağlayıcı sözleşmeleri ve anahtarları; son gün 23 Aralık. AI kapalıdır (K-01); bu yalnız hazırlıktır.
   - AG-020 ürün ailesi taslağı onayı.
   - AG-042 emanet kabulünde belge ve tartım şartı.
4. **Baskı (ADR-PRT-001).** Otomatik baskı kapalı; işi durdurmuyor. Otomatik baskıyı açmadan önce karar gerekenler:
   - Yazıcıya gönderim yolu (öneri: şirket içi aracı servis)
   - Hedef yazıcı (öneri: şirket başına tek muhasebe yazıcısı)
   - "Basıldı" teyidi (öneri: yazıcı başında elle teyit)
   - Aracının dekont dosyasına erişimi (öneri: iş başına kısa ömürlü erişim)
   - Baskı geçmişinin saklama süresi (öneri: 10 yıl)
5. **#1189:** 7885362903 ve 7885736810'un kapanış satırları ile bugünkü kararların SINAN-CEVAP satırları yalnız Sinan'ca yazılır.
6. **#1439:** 21 Aralık ~06.00 UTC'de main'e tek işlem onayı istenecek.

## Düzeltme notu (20 Aralık ~17.45 UTC, Sinan'ın değerlendirmesi üzerine)

- #1500: Rapor anında son belge farkının incelemesi bekleniyordu; "trene hazır" ifadesi erkendi. 17.29 UTC'de iki DELTA-OK geldi.
- Soru 10: FNS-D236 zaten karar ("asıl fiş kesinleşene kadar karşı olay bekler; asıl taslak iptal edilmez"). Oturumun önerisi bu kararla çelişir. Soru listeden çıkarıldı; #1441 yazarına FNS-D236'ya uyması bildirildi.
- Soru sırası (Sinan, ~17.45): 1–4 ilk grup, 5–8 ikinci grup. Her kartta mevcut davranış, önerilen değişiklik ve seçimin izin vereceği somut işlem yazılır.
