# Sinan Kararları — 15 Aralık 2026 (Kasa EK5: masraf ödemesinde banka kaynağı, ters fiş dilimi, onaylı fiş, hazırlayan)

Bu belge önceki karar dosyalarını silmez; FNS-D228–FNS-D231'i ekler. FNS-D206–FNS-D227
(`SINAN_KARARLARI_2026-12-14_KASA.md`, `…_2026-12-15_KASA_EK1.md`, `…_EK2.md`, `…_EK3.md`, `…_EK4.md`) aynen geçerlidir.
FNS-D228, EK3 Sınırlar'daki "banka kaynaklı masraf ödemesi" `NEEDS-SINAN` maddesini; FNS-D230, "masraf ödemesinde onaylanmış
fişin reddi" maddesini kapatır. FNS-D229, FNS-D227'nin kapsamını masraf ödemesi reddine genişletir.

**Kaynak:** Sinan, 15 Aralık 2026, Claude Code oturumu `session_015Usc2qJqNNq6jssQU5j5zM` kart cevapları. Sorular #1445
(masraf ödemesi dört göz) iki bağımsız K3 review bulgularından doğdu. "(Önerilen)" işareti soranındır; seçenekler
açıklamalarıyla aşağıdadır.

## Soru ve cevaplar

| # | Soru | Cevap | Seçilen seçeneğin açıklaması |
|---|---|---|---|
| K25 | Masraf ödemesi bankadan yapıldığında, kasadaki gibi davransın mı? (Kayıtta muhasebe olayı oluşur, başka biri reddederse ret gününde ters kayıt ve muhasebeye karşı olay gider.) Kararlarda bu yalnız kasa için yazılı; banka kısmı açık kalmıştı. | **Evet, bankada da aynı (Önerilen)** | Banka kaynaklı masraf ödemesi de kayıtta muhasebe olayı üretir; reddedilirse ret gününde ters kayıt ve karşı olay oluşur. Kod bugün böyle çalışıyor. (Seçilmeyenler: "Hayır, yalnız kasa": Banka kaynaklı masraf ödemesinin reddinde karşı olay üretilmez; bankada ret şimdilik kapalı kalır veya ayrıca kararlaştırılır. "Bankada ret olmasın": Banka kaynaklı masraf ödemesi kaydedildikten sonra reddedilemez; yalnız onaylanabilir.) |
| K26 | Reddedilen masraf ödemesinin muhasebedeki ters fişi (karşı olayın tüketicisi) de virman/döviz gibi canlıya geçişten önce bitmesi şart olan ayrı dilime girsin mi? | **Evet, aynı dilime girsin (Önerilen)** | FNS-D227'deki canlı öncesi muhasebe dilimi masraf ödemesi reddini de kapsar; canlıdan önce eski ret olaylarını bir kez yeniden okur. (Seçilmeyen: "Ayrı dilim, canlıyı beklemesin": Masraf ödemesi ters fişi sonraya kalır; canlıya geçiş bunu beklemez (bu sürede ret için muhasebe fişi oluşmaz).) |
| K27 | Bir masraf ödemesinin muhasebe fişi zaten onaylandıysa, ödeme yine de reddedilebilsin mi? | **Evet, ters fiş muhasebede onaya düşsün (Önerilen)** | Virmandaki K20 kararıyla aynı: ödeme reddedilir, kasa/banka ters kaydı olur, muhasebe ters fişi muhasebede onaya düşer. (Seçilmeyen: "Hayır, önce muhasebe iptal etsin": Fişi onaylı ödeme reddedilemez; önce muhasebede fiş ters çevrilmelidir.) |
| K28 | Masraf ödemesinde hazırlayan kişi de onaylayamasın mı (kaydeden zaten onaylayamıyor)? | **Evet, hazırlayan da onaylayamaz (Önerilen)** | FNS-D208 'hazırlayan ≠ onaylayan' metniyle aynı; kod bugün böyle. Onay için hazırlayan ve kaydedenden farklı üçüncü bir kişi gerekir. (Seçilmeyen: "Yalnız kaydeden onaylayamaz": Hazırlayan, kaydeden başkaysa onaylayabilir; iki kişi yeterli olur.) |

## Kararlar

| No | Konu | Karar | Etkilenen yer |
|---|---|---|---|
| FNS-D228 | Banka kaynaklı masraf ödemesi (K25) | FNS-D224 banka kaynaklı masraf ödemesine de uygulanır: muhasebe olayı kayıtta oluşur; başka kişi reddederse ret gününde banka ters kaydı yazılır ve karşı olay yayımlanır (olay sözleşmesinin adı `finance.expense-payment.rejection-reversed.v1` uygulama ayrıntısıdır, geri alınabilir). | Masraf ödemesi (banka), Muhasebe olayı |
| FNS-D229 | Masraf ödemesi reddinin ters fişi (K26) | FNS-D227'deki canlı öncesi Muhasebe dilimi masraf ödemesi reddinin karşı olayını da ters fiş taslağına çevirir; bu dilim bitmeden canlıya geçilmez ve canlıdan önce yayımlanmış masraf ödemesi ret olaylarını da tek seferlik yeniden okur. | Masraf ödemesi, Muhasebe, canlıya geçiş kapısı |
| FNS-D230 | Muhasebe fişi onaylı masraf ödemesinin reddi (K27) | Muhasebe fişi onaylanmış masraf ödemesi de reddedilebilir; kasa/banka ters kaydı ret gününde yazılır; muhasebe ters fişi FNS-D229 dilimiyle Muhasebe'de onaya düşer (FNS-D223 ile aynı ilke). | Masraf ödemesi, Muhasebe |
| FNS-D231 | Masraf ödemesinde onaylayan (K28) | Kayıt sonrası masraf ödemesinin onaylayanı hem kaydedenden hem hazırlayandan farklı kişidir (FNS-D208). Hazırlayanla kaydedenin farklı kişi olması bu kararla istenmez. | Masraf ödemesi, dört göz |

## Sınırlar

- `NEEDS-SINAN` (açık, karar değil; bugünkü kod davranışı geçicidir):
  - Kuralın yürürlüğe girdiği gün henüz kaydedilmemiş (taslak veya eski düzende onaylanmış) masraf ödemelerinin hangi
    sırayla tamamlanacağı. Kod bugün bunları eski "önce onay, sonra kayıt" sırasıyla tamamlar.
  - Kayıt sonrası masraf ödemesini hazırlayanın (ve taslağı düzeltenlerin) **reddedip** reddedemeyeceği. Kod bugün onay ve
    ret için aynı yolu kullanır ve hazırlayanın/düzeltenin reddini de geri çevirir.
  - Onaylayanın taslağı düzeltenlerden de farklı olması (FNS-D118 ile ilişkisi): kod bugün düzeltenleri de onaydan
    dışlar; FNS-D231 bunu ayrıca karara bağlamaz.
  - Eski virmanlarda "kural öncesi" görünümü (EK3/EK4'ten açık).
  - Retten sonra banka kanıtı/ekstre eşleşmesi; ters kaydın belge numarası; `finance.cash-transfers.approve` ve diğer onay
    yetkilerinin grant'ı.
- Sıra: bu dosya EK3 (#1437) ve EK4 (#1442) dosyalarına atıf yapar; trene EK3 → EK4 → EK5 sırasıyla girer.
- Grant/rol ataması, deployment, environment, secret, Settings etkinleştirme, Critical, production, `OPEN-*` kapatma ve
  `.claude/settings.json` insan kapıları aynen sürer.
