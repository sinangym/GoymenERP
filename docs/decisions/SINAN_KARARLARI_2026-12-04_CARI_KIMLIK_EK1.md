# Sinan Kararları — 4 Aralık 2026 EK1 (Cari kimlik türü değişimi, tarihli yurt dışı kimlik, numara eklemede tek yol, belgede varış ülkesi, ihraç kayıtlı satışın ihracat takibi)

Bu belge önceki karar dosyalarını silmez; KIM-D82, KIM-D83, KIM-D84, SAT-D482 ve SAT-D483'ü ekler. KLN-D38,
KIM-D73, KIM-D76, KIM-D77, KIM-D78, KIM-D79, KIM-D80, SAT-D140, SAT-D147 ve SAT-D148 geçerli kalır.

KIM-D82, `SINAN_KARARLARI_2026-12-04_CARI_KIMLIK.md` "Sınırlar" bölümündeki "Bunun için ayrı bir talep türü veya akış
bu belgede seçilmedi" notunu cevaplar ve Issue #1189'daki `NEEDS-SINAN` yorumunu (7410915268) kapatır. KIM-D84,
KIM-D78'in uygulamasını netleştirir. O dosyalar değiştirilmez.

**Kaynak:** Sinan, 4 Aralık 2026, Claude oturumunda (`session_015Usc2q8jAFkcFZYEt8FyHS`, P2-c3 / PR #1216) iki soru
kartına verdiği cevaplar; Issue #1189 yorum 7417110929'da kayıtlı. "(Önerilen)" işaretleri soranındır. İkinci soruya ilk kartta serbest metinle cevap verdi;
metin aynen:

> Burda ülke koduda sürekli değişebilir ihraç kayıtlı satışlarda ihracatçı firma farklı ülkelere ihracat yapabilir
> ülke değişebilir buna göre bu yapı ile ilgili genel değerlendirme yap

Bunun üzerine Claude üç ayrı "ülke" kavramını ayırdı: (1) cari kartındaki yurt dışı kimlik ülkesi, alıcının vergi
kaydının ülkesidir ve nadiren değişir; (2) malın gideceği varış ülkesi her sevkiyatta değişebilir ve belgeye aittir;
(3) ihraç kayıtlı satışta alıcı yurt içindeki ihracatçıdır, onun kartında yurt dışı ülke hiç yoktur; ihracatçının
malı hangi ülkeye ihraç ettiği ihracat takibinin bilgisidir. Numara ekleme sorusu bu ayrımla ikinci kartta yeniden
soruldu.

## Soru ve cevaplar

| # | Soru | Cevap | Seçilen seçeneğin açıklaması |
|---|---|---|---|
| 1 | Cari kartında vergi kimliğinin türü (yurt içi VKN/TCKN ↔ yurt dışı kimlik) nasıl değişsin? Bugün yolu yok; kart 409 ile reddediyor. KLN-D38 yanlış girişi (aynı cari, gerekçeli ve onaylı düzeltme) ve başka tüzel kişiye dönüşmeyi (yeni cari, öncül/halef bağı) ayırıyor. | Onaylı talep, yanlış girişte (Önerilen) | KLN-D38/1 gibi: yanlış türle açılmış caride değişiklik talebi öbür türü de önerebilir (VKN yerine yurt dışı kimlik ya da tersi). Gerekçe zorunlu, hazırlayan onaylayamaz, onaylayan eski ve yeni değeri birlikte görür. Tek onay, tek adım; fatura ve mükerrer kontrolü her an tek kimliğe bakar. Gerçek tüzel kişi değişikliği KLN-D38/2'deki gibi yeni cari ve öncül/halef bağıyla yapılır. Seçilmeyenler: "Kaldır, sonra ilk giriş: yalnız yurt dışı kimlik onayla kaldırılır (KIM-D80); sonra VKN ilk giriş olarak doğrudan, onaysız yazılır. VKN kaldırılamadığı için VKN'den yurt dışı kimliğe geçiş olmaz. Bugünkü kodla fiilen mümkün olan yol budur." · "Tür hiç değişmez: yanlış türle açılmış cari pasife alınır ve doğru türle yeni cari açılır; 409 metni bunu söyler. Onaylı kaldırmadan sonra VKN girişi de kapatılır." |
| 2a | Ülkesi kayıtlı, numarası boş yurt dışı caride numara eklemek doğrudan ve audit'li ilk giriştir (KIM-D78). PR #1216'daki değişiklik talebi formu da aynı ülkeye numara eklemeyi kabul ediyor; ekranda aynı iş için iki yol var. Ne yapılsın? | Serbest metin (yukarıda aynen) | Karar verilmedi; genel değerlendirme istendi. Soru 2b olarak yeniden soruldu. Sunulan seçenekler: "Tek yol: doğrudan giriş (Önerilen): talep formu yalnız numara eklemeyi kabul etmez ve kullanıcıya 'numarayı doğrudan girin' der; talep yalnız ülkeyi değiştirmek, kayıtlı numarayı değiştirmek/silmek veya kimliği kaldırmak için kalır. Ekranda karışıklık olmaz." · "İki yol kalsın: doğrudan giriş durur; isteyen numarayı onaylı talep yoluyla da ekleyebilir. Daha sıkı ama aynı iş için iki düğme görünür." |
| 3 | Onaylı yurt dışı kimlik değişikliği (ülke ve numara) şu an yalnız audit'te kalıyor; VKN, unvan ve e-belge durumu ise tarihli tutuluyor (KLN-D38/4). Yurt dışı kimlik de tarihli tutulsun mu? | Evet, tarihli tutulsun (Önerilen) | Onaylı yurt dışı kimlik değişikliği ve kaldırma da VKN gibi tarihli kimlik geçmişine yazılır. Geçmiş tarihli bir belge, kendi tarihindeki ülke ve numarayı gösterir. Ayrı bir dilimde (K3, migration) yapılır. Seçilmeyen: "Şimdilik yalnız audit: değişiklik audit'te kalır; tarihli geçmiş, e-Belge katmanı (İP-23) başladığında yeniden ele alınır. O zamana kadar geçmiş tarihli belge bugünkü kimliği görür." |
| 4 | "Ülke" bilgisi ikiye ayrılsın mı? (1) Cari kartındaki yurt dışı kimlik ülkesi: alıcının vergi kaydının ülkesi; nadiren değişir, değişikliği onaylı ve tarihli. (2) Malın gideceği varış ülkesi: sipariş, irsaliye ve fatura üzerinde, siparişteki teslim adresinin yanında; her belgede serbestçe seçilir, onay gerekmez. (İhraç kayıtlı satışta alıcı yurt içindeki ihracatçı olduğu için onun kartında yurt dışı ülke hiç yoktur.) | Evet, ayrılsın (Önerilen) | Belgeye "varış ülkesi" eklenir. Doğrudan ihracatta zorunlu olur; varsayılanı carinin ülkesidir ve değiştirilebilir. Yurt içi ve ihraç kayıtlı satışta boş kalabilir. Kart ülkesi yalnız gerçek düzeltmede, onayla değişir. Tasarım ve kod ayrı bir dilimde (Satış + e-Belge temeli) yapılır. Seçilmeyen: "Hayır, kart ülkesi yeter: belgede ayrı varış ülkesi tutulmaz. Varış ülkesi değişen her satış, karttaki onaylı değişiklikle yürür; bu da her sevkiyat farkında onay demektir. e-Belge katmanında yeniden bakılır." |
| 2b | Ülkesi kayıtlı ama numarası boş yurt dışı caride numara eklemek doğrudan ve audit'li ilk giriştir (KIM-D78). PR #1216'daki değişiklik talebi formu da aynı ülkeye numara eklemeyi kabul ediyor; ekranda aynı iş için iki yol var. Ne yapılsın? | Tek yol: doğrudan giriş (Önerilen) | Talep formu yalnız numara eklemeyi kabul etmez ve "numarayı doğrudan girin" der. Talep yalnız ülkeyi değiştirmek, kayıtlı numarayı değiştirmek/silmek, kimliği kaldırmak veya yanlış girilmiş türü düzeltmek için kalır. Seçilmeyen: "İki yol kalsın: doğrudan giriş durur; isteyen numarayı onaylı talep yoluyla da ekleyebilir. Ekranda aynı iş için iki yol görünür." |
| 5 | İhraç kayıtlı satışta (KDVK 11/1-c) ihracatçı malı belirli bir sürede ihraç etmeli (yasada teslimi izleyen ay başından itibaren üç ay; mali müşavir teyit etmeli). Bizim KDV iademiz de ihracatçının ihraç bilgisine (gümrük çıkış beyannamesi) dayanır. Bu takip ERP'de yapılsın mı? | Evet, ERP'de izlensin (Önerilen) | İhraç kayıtlı fatura veya sevkiyatın altında ihracatçının bildirdiği beyanname no, tarih ve varış ülkesi girilir. Süre dolmadan Work'te uyarı çıkar. Süre ve uyarı günü mali müşavir teyidiyle Ayarlar'da tutulur, sabit kod olmaz. Ayrı bir dilimde yapılır. Seçilmeyen: "Hayır, ERP dışında kalsın: takip mali müşavir ve Mikro tarafında yapılır. ERP yalnız siparişte 'ihraç kayıtlı' durumunu ve belge no/tarihini tutar (bugünkü SAT-D147)." |

## Kararlar

| No | Konu | Karar | Etkilenen yer |
|---|---|---|---|
| KIM-D82 | Vergi kimliği türünün değişimi (KLN-D38/1, KLN-D38/2, KIM-D79, KIM-D80) | Yanlış türle açılmış caride kimlik türü onaylı değişiklik talebiyle düzeltilir: talep yeni değer olarak öbür türü önerebilir (VKN/TCKN yerine yurt dışı kimlik ya da tersi). Gerekçe zorunludur, talebi hazırlayan onaylayamaz, onaylayan eski ve yeni değeri birlikte görür. Değişim tek onayla, tek adımda olur; fatura ve mükerrer kontrolü her an tek kimliğe bakar (KIM-D79). Gerçek tüzel kişi değişikliği bu yolla yapılmaz; KLN-D38/2'deki gibi yeni cari açılır ve eski cariye öncül/halef bağıyla bağlanır. Uygulama ayrıntısı (geri alınabilir; Sinan'ın cevabında yok, KIM-D76'dan türetildi): onay, vergi kimliği değişiklik talebinin mevcut onay izniyle yapılır ve yeni izin kaydedilmez; izin K3 diliminin review'unda yeniden bakılır. Talep türü, ret kodları ve ekran metinleri de dilimde belirlenir. | Cari aggregate'i, VKN ve yurt dışı kimlik değişiklik talepleri, cari kartı; ayrı K3 dilimi |
| KIM-D83 | Yurt dışı vergi kimliğinin tarihli tutulması (KLN-D38/4, KIM-D77, KIM-D80) | Onaylı yurt dışı kimlik değişikliği ve kaldırma, VKN gibi tarihli kimlik geçmişine yazılır. Geçmiş tarihli bir belge kendi tarihindeki ülkeyi ve numarayı gösterir. Ayrı bir K3 diliminde (migration) yapılır. | Cari tarihli kimlik geçmişi (PartyIdentityRevision / PartyIdentityAsOf), fatura ve e-Belge kimlik okuması |
| KIM-D84 | Kayıtlı ülkeye numara eklemede tek yol (KIM-D78'i netleştirir) | Ülkesi kayıtlı, numarası boş yurt dışı caride numara yalnız doğrudan girişle (KIM-D78) eklenir. Değişiklik talebi yalnız numara eklemeyi kabul etmez ve kullanıcıya numarayı doğrudan girmesini söyler. Talep yalnız ülkeyi değiştirmek, kayıtlı numarayı değiştirmek veya silmek, kimliği kaldırmak ve yanlış girilmiş türü düzeltmek (KIM-D82) için kalır. Uygulama ayrıntısı (geri alınabilir): ret kodu ve metin dilimde belirlenir. | Yurt dışı kimlik değişiklik talebi komutu ve cari kartı formu (PR #1217, P2-c4a) |
| SAT-D482 | Belgede varış ülkesi (cari kart ülkesinden ayrı) | Malın gideceği varış ülkesi sipariş, irsaliye ve fatura üzerinde, siparişteki teslim adresinin yanında tutulur; her belgede serbestçe seçilir, onay gerekmez. Doğrudan ihracatta zorunludur; varsayılanı carinin ülkesidir ve değiştirilebilir. Yurt içi ve ihraç kayıtlı satışta boş kalabilir. Cari kartındaki yurt dışı kimlik ülkesi alıcının vergi kaydının ülkesidir; yalnız gerçek düzeltmede, onayla değişir (KIM-D80, KIM-D83). Tasarım ve kod ayrı bir dilimde (Satış + e-Belge temeli) yapılır. | Satış siparişi, irsaliye, fatura; e-Belge temeli (İP-23) |
| SAT-D483 | İhraç kayıtlı satışta ihracat takibi (SAT-D140, SAT-D147, SAT-D148) | İhraç kayıtlı fatura veya sevkiyatın altında ihracatçının bildirdiği gümrük beyannamesi numarası, tarihi ve varış ülkesi girilir. İhraç süresi dolmadan Work'te uyarı çıkar. Süre ve uyarı günü mali müşavir teyidiyle Ayarlar'da tutulur; sabit kod olmaz. Uygulama ayrıntısı (geri alınabilir; cevaptaki "teyidiyle" ifadesinden türetildi): teyit edilmemiş değer girilmez. Ayrı bir dilimde yapılır. | Satış (ihraç kayıtlı fatura/sevkiyat), Ayarlar, Work uyarısı |

## Uygulama sırası

- PR #1216 (P2-c3, KIM-D80) bu kararlardan önce iki bağımsız review almıştı ve olduğu gibi merge edildi. Onun talep
  formu yalnız numara eklemeyi de kabul ediyordu; bu, KIM-D84'ün tek yoluna aykırı bir veri üretmez (talep onaylıdır,
  daha sıkıdır).
- KIM-D84, PR #1217'de (P2-c4a) tek başına K2 olarak uygulanır: migration, constraint, izin, para veya modüller arası
  sözleşme değişmez; yeni bir ret kodu eklenir. Uygulama ayrıntısı (geri alınabilir): KIM-D84 talep oluşturmayı
  kapatır; #1217'den önce açılmış bir "yalnız numara ekleme" talebinin onayı reddedilmez (canlı öncesi gerçek veri yok).
- KIM-D82 ayrı cari dilimindedir (K3; tür değişimi talebi, cari kartı).
- KIM-D83 ayrı K3 dilimidir (migration).
- SAT-D482 ve SAT-D483 Satış diliminde, e-Belge temeliyle (İP-23) birlikte planlanır.

## Sınırlar

- İhraç kayıtlı satışta ihraç süresi ve uyarı günü bu kararda seçilmedi; mali müşavir teyidiyle Ayarlar'a girilir.
  Teyit gelene kadar uyarı çalışmaz.
- Süre dolduğu hâlde ihracat bildirilmezse ERP'nin ne yapacağı (uyarının ötesinde) bu kararda seçilmedi; ihracat
  takibi diliminin tasarımında Sinan'a sorulacak.
- Varış ülkesinin e-Fatura/e-Arşiv'de nasıl gösterileceği e-Belge katmanında (İP-23) ve mali müşavir onayıyla
  belirlenir (SAT-D148).
- Deployment, environment, secret, Settings aktivasyonu, grant/rol/Critical, production aktivasyonu, `OPEN-*` kapatma
  ve `.claude/settings.json` insan kapıları değişmedi.
