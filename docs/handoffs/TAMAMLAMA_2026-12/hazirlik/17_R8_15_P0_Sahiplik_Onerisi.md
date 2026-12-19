# R8 — Sahipsiz 15 P0 kaydı: sahiplik önerisi (20 Aralık 2026)

> Sinan R8 §7: koordinasyon dağılımı onaylandı (H / Açılış-mutabakat / E). Bu dağılım **15 yeni geliştirme izni vermez**. Aşağıdaki her
> satır öneridir; uygulama izni yalnız MRK-057 için (AG-178, R8 §4) vardır. 81 kaydın tamamı açılış değerlendirmesinde kalır; R7'deki
> 10/7/35/29 kırılımı tarihsel olarak korunur; 52 yalnız 2–4. gruplarda kod veya karar+kod gereken kayıt sayısıdır.
> Dosya sınırı modül/klasör düzeyindedir; tam dosya listesi sahip oturum tarafından açılışta `git ls-tree` ile doğrulanıp koordinatöre
> bildirilir. Hiçbir P0 toplu ertelenmedi.

## Yük notu
- **H (22 Aralık):** ilk iş AG-041; AG-020 ve AG-042 karar bekliyor. Dokuz kayıttan yalnız karar gerektirmeyen üçü (181, 251, 255) kesime aday; 251 AG-042 kararına bağlı. Karar bekleyen altı üretim kaydı (043, 231, 233, 234, 235, 399) karar gelmeden başlamaz.
- **Açılış/mutabakat şeridi** (`claude/ip08-m1-mutabakat`, taslak #1476): AG-002/009/023/025 ile dolu. 067 ve 225 aynı konu (ortak Mikro kodunda kg maliyeti); ortak düzeltme olasılığı var, iki kabul ayrı korunur.
- **E (21 Aralık):** AG-062, AG-178 (P1), AG-081, AG-049, AG-176 koordinasyonu. 205 ve 208 karar bekliyor; AG-096 (Ocak dalgası) kapanış kanıtı sağlamaz.

## Tablo

| MRK | Konu | Önerilen tek sahip | Gereken karar | Dosya sınırı (modül/klasör) | Ölçülebilir kabul (P15'ten, korunur) | Hedef sürüm | Uygulama izni |
|---|---|---|---|---|---|---|---|
| 043 | Eksik tartımı artırma, ikinci kişi onayı | H | Üretim hatlarının fiilî kullanımı (4 Ocak'ta hangi hat çalışıyor) | Manufacturing (beyan/kapanış), Inventory maliyet okuması yalnız port | Yetkisiz kararda ilk bakiye korunur; başarıda eski beyan neti 0, yeni beyan tek, adet 10; fazla 0,001 kg kapanışı engeller; iki kapanışta 15.000 TL tek etkin maliyet | Karar gelince; kesim adayı değil | Yok |
| 231 | Sıralı bant onayında net en taşınmıyor | H | Aynı (hat kullanımı) | Manufacturing.Domain/Plans/Slitting*, Engines/Slitting, ön yüz manufacturing/ | Eksik en, bant taşması, dar rulo ayrı engel; hiçbirinde tahsis yok; tek onay, etiket başına bir tahsis, toplam 14.000 kg | Karar gelince | Yok |
| 233 | Soğuk hadde planında zorunlu fire | H | Soğuk hadde hattının fiilî kullanımı | Manufacturing.Domain/Engines/ColdRolling, plan onayı | Boş fire eksik, girişe eşit fire ret; 0'da 785 kg/125 m, 12,56'da 772,440 kg/123 m; sonraki emirde 772,500 kg tartılmış etiket kaynak | Karar gelince | Yok |
| 234 | TUB-004 birim kg hassasiyeti | H | AG-020 kararı + hat kullanımı | Manufacturing hesap/plan; formül calculator (backend) | 6,333 / 6,334 / 6,335 kg; 5. basamak ret; 6,3345 → 6,336 erken yuvarlama hatası; istek, hesap, onayda aynı adet ve birim değer | AG-020 kararından sonra | Yok |
| 235 | Boy kesme reddi plan onayında tekrar sınanmıyor | H | Hat kullanımı | Manufacturing.Domain/Engines/CutToLength, Plans/CutToLengthSpec, plan onayı | 31,40000785 ve 31,40785 kg talepte onay/tahsis yok; tek onay, tek 31,400 kg tahsis, 18,600 kg serbest; eski sürüm etkisiz | Karar gelince | Yok |
| 251 | Müşteri malı sipariş bağı olmadan tahsis | H | AG-042 kararı | Manufacturing CustomerOwnedInputGuard, Inventory tahsis yalnız port | Geçersiz durumda tahsis 0; geçerli onay 6 kg'ı bir kez ayırır; bağ kaldırılınca siparişsiz etkin tahsis yok; fiziksel 40 kg, ayrılmamış 34 kg | AG-042 kararından sonra kesim adayı | Yok |
| 255 | Giden fason kabulü ↔ fiilî dönüş mutabakatı | H | Yok | Logistics Subcontract (H'nin yasak listesinde Logistics/** var → ek sınır onayı gerekir) | İlk aşamada dış stok 500 kg; fazla/yinelenen kabul engellenir; iptal yalnız 300 kg fatura hakkını açar; dış bakiye 0, hizmet 788 kg, vergisiz 1.970 TL | Kesim adayı (sınır onayına bağlı) | Yok |
| 399 | Kapanış ve maliyetin WIP tanımları | H | WIP devir yöntemi (oransal / diğer) | Manufacturing kapanış, maliyet calculator | Ölçümlü fark 0, ölçümsüz 12 kg; oransal seçilirse 3.888 / 432 TL; iki dönem toplamı 4.320 TL | Karar gelince | Yok |
| 181 | Sayımda tahsisli adedin korunması | H | Yok | Inventory stok sayımı (InventoryStockCount*), Api/WorkRuntime/*StockCount* (H'nin yasak listesindeki realization/StockLedger/Transfer dışında; doğrulanacak) | 3 adet eksik sayımda 1 adetlik tahsis açığı görünür; karar sonrası adet ve kg tutarlı; tekrar işlemde tek düzeltme | Kesim adayı | Yok |
| 067 | Ortak Mikro kodunda kg maliyeti | Açılış/mutabakat şeridi (Finans maliyet kuralına katkı) | Yok | Inventory ortalama maliyet (InventoryAverageCost*), mutabakat aracı | 600 + 400 kg, 25 TL/kg → 25.000 TL; ikinci kartta 24,50 TL → 200 TL fark kapanışı durdurur | Kesim adayı | Yok |
| 225 | Ortak Mikro kodunda kg maliyeti (ikinci örnek) | Açılış/mutabakat şeridi | Yok | 067 ile aynı; ortak düzeltme olabilir, kabul ayrı | Aynı konumda tek Mikro, A 600 kg, B 400 kg, 25 TL/kg → 15.000 / 10.000 TL; emanet değer dışı; 26 TL'de fark görünür | Kesim adayı | Yok |
| 452 | Şirket ortalamasında dışarıdaki öz mal | Açılış/mutabakat şeridi | Dış depodaki öz malın satış marjı kapsamı (Sinan teyidi) | Inventory ortalama maliyet okuması, marj raporu | Dahilse iki kesitte 14,0000 TL/kg; yalnız işletme içi sayılırsa 10,0000 ve 12,5000 TL/kg; kapsamda eksik maliyet varsa marj verilmez | Karar gelince | Yok |
| 057 | 100 ve 101. tahsise erişim | E | Yok | AG-178 kartındaki sekiz dosya | AG-178 kabulü (99/100/101/150, 100 kapalı + 1 etkin, tek çıkış) | Kesim adayı | **Var (R8, AG-178)** |
| 205 | Kantar fazla kg hesabında değişen stok kesiti | E | Kantar fazla kg için sabit stok kesiti kuralı | Logistics kesin sevk/kantar (E'nin DefiniteShipment sınırı; Loading/** A'da) | Her iki sırada 6 kg fazla ve onay; ikinci grupta tam karşılık; sevk ikinci kez düşülmez; ilk stok kesiti ve tek tartı kararı saklanır | Karar gelince | Yok |
| 208 | Satış kantar farkı politika bağlantısı | E | Satış kantar farkı politikası ve eşik | 205 ile aynı | 4,999 kg eşik altı, 5 kg onayda; ayarsız ikisi de onaya; eksi fark fazla ürünü kapatmaz; ilk oran, bant sonucu, tekil onay belge bazında saklanır | Karar gelince | Yok |

## Kapsam dışı önerisi
Bu turda hiçbir kayıt için kapsam dışı önerilmedi. Hat kullanımı kararı bir hattın 4 Ocak'ta çalışmadığını gösterirse, ilgili kayıt
için ayrı ayrı şu alanlarla öneri gelir: işlevin nasıl kapalı kalacağı (menü/izin/ayar), etkisi, sorumlusu, yeniden değerlendirme tarihi.

## Banka ödemesi gönderim geçişi (OPEN-PRINT-03, ADR-PRT-002) — Finance tek yazar önerisi

- Mevcut görev tanımlarında `ManualBankPayment*` geçişinin Finance yazarı **yok**. B'ye Finance geçişi ve ortak kayıt yazma izni verilmedi.
- **Öneri (atanmadı):** Finans (FX/DBS/kart) şeridi tek yazar. Gerekçe: aynı oturum `FinanceDbContext.cs`'e zaten #1470 (DBS) ve #1479
  (şirket kartları) ile yazıyor; ikinci bir Finance yazarı aynı dosyada çakışma üretir.
- **Çakışma sırası:** açık PR'lardan `FinanceDbContext.cs`'e #1102, #1109, #1441, #1470, #1479; `FinanceEndpoints.cs`'e #1102, #1109,
  #1377, #1440, #1441; `WorkDecisionHostV1.cs`'e #1441 dokunuyor. Banka ödemesi geçişi bu dosyalarda #1470/#1479 head'leri sabitlendikten
  sonra başlar; Work tarafı (`WorkDecisionHostV1*`) #1441 ile sıralanır.
- **Dosya listesi (ADR-PRT-002 §1'den, B'nin önerisi; doğrulanacak):** FinanceRows / FinanceDbContext (kısıt), yeni migration
  `AddManualBankPaymentSubmission` (Down THROW), sözleşmede `SubmitAsync` + `CanApprove`, `ManualBankPaymentService` (+ ApprovalSafety /
  Guarded), WorkInbox kaynağı, FinanceAction/izin portu, FinanceEndpoints, WorkDecisionHost. Ön yüz: ManualBankPayment sayfaları
  (Claude ön yüz yazarı). Ortak kayıtlar (ErpPermissions, capabilities, FinanceModuleExtensions bağlantısı, OpenAPI/kurtarma/parmak izi
  pin'leri) koordinatörde. B yalnız Printing ve kasa adaptörü.
- K3 (para + durum geçişi + migration + yetki): iki bağımsız inceleme ve gerçek SQL kanıtı.
