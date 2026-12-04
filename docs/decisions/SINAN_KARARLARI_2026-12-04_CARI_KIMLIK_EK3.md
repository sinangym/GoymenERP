# Sinan Kararları — 4 Aralık 2026, ek 3 (ürün kodu grupları, açılış sayımında kart eşlemesi, sac kartları, Mikro satış/alış kodu, çelik hasır)

Bu belge önceki karar dosyalarını silmez; KIM-D89, KIM-D90, KIM-D91, KIM-D92 ve KIM-D93'ü ekler. DEC-PRD-004,
DEC-STK-007, YOL-D51, YOL-D54, KIM-D60, KIM-D61, KIM-D66, KIM-D69 ve KIM-D72 geçerli kalır; bu kararlar onların
uygulama ayrıntılarını seçer veya kapsamını genişletir. O dosyalar değiştirilmez.

**Kaynak:** Sinan, 4 Aralık 2026, Claude oturumunda (`session_015Usc2q8jAFkcFZYEt8FyHS`) doldurma dosyalarından
(ürün kartı hazırlık, cari açılış şablonu) çıkan iki soru kartına verdiği cevaplar; Issue #1189 yorum 7419392754'te
kayıtlı. "(Önerilen)" işaretleri soranındır. İki soruya serbest metinle cevap verdi; metinler aynen:

> Ana grup, sac, boru&profil, inşaat demiri&çelikhasır, haddeprofili(hea,heb,ipe,npu,npi, köşebent, lama,silme,kare)

> Sac, brp, ıns, had

> Erp de tek kod tutulsun bence ama ilgili carinin 120,320 gibi mikro kodları için erp deki cari kartta bu alanları
> farklı girebileceğim alanlar olsun, böylelikle alış satış gibi türe göre erp mikroya hangi kodu kullanarak
> göndereceğini bilmmiş olur

## Soru ve cevaplar

| # | Soru | Cevap | Seçilen seçeneğin açıklaması |
|---|---|---|---|
| 1 | ERP ürün kodu "grup ön eki + sıra" biçiminde (DEC-PRD-004; bugün sistemde yalnız SAC grubu var). Ürün kartı Excel'indeki "Ürün grubu kodu" için gruplar nasıl olsun? | Serbest metin (yukarıda aynen) | Dört ana grup: Sac; Boru ve profil; İnşaat demiri ve çelik hasır; Hadde profili (HEA, HEB, IPE, NPU, NPI, köşebent, lama, silme, kare). Sunulan seçenekler: "Ana grup başına (Önerilen): az sayıda grup: SAC (rulo, kesilmiş sac, bant), BRU (boru, kutu profil), PRF (HEA/HEB/IPE/NPU/NPI), KSB (köşebent), CBK (lama/silme, kare demir), DMR (inşaat demiri). Kod örneği PRF-000123. Aile zaten kartta ayrı alan olduğu için koddan okunması gerekmez." · "Aile başına: 19 aileye 19 ön ek (HEA, HEB, IPE, HRC, CRC, BRY, KPR …). Koddan aile hemen anlaşılır ama grup listesi uzun olur ve yeni ailede yeni ön ek gerekir." · "Mikro'daki gruplar aynen: Mikro'da kullanılan stok grup kodları ön ek olur. Alışkanlık korunur; Mikro grupları ERP aileleriyle uyuşmuyorsa karışıklık çıkar." |
| 1b | Dört ana grubun kod ön ekleri ne olsun? | Serbest metin: "Sac, brp, ıns, had" | Ön ekler SAC, BRP, INS, HAD. Sunulan seçenekler: "SAC, BRP, DMR, HDP (Önerilen): SAC = sac (rulo, kesilmiş sac, bant); BRP = boru ve kutu profil; DMR = inşaat demiri ve çelik hasır; HDP = hadde profili (HEA, HEB, IPE, NPU, NPI, köşebent, lama, silme, kare). SAC sistemde zaten var." · "SAC, BOR, INS, HAD: SAC = sac; BOR = boru ve profil; INS = inşaat demiri ve çelik hasır; HAD = hadde profili." |
| 2 | Açılış stoğu Mikro stok koduyla ERP kartına eşleşiyor. Mikro'da tek kod olan bir ürün ERP'de birden çok kart olabilir (ör. Mikro'da tek "HEA 200", ERP'de 12 m ve 6 m ile kaliteye göre ayrı kartlar). Ne yapılsın? | Sayımda ERP kartı yazılsın (Önerilen) | Açılış sayımı zaten etiket etiket yapılıyor; boy ve kalite etikette görülür. Sayım dosyasında her etiket ERP kartıyla yazılır, Mikro kodu yalnız karşılaştırma için kalır. Mikro ile toplam kg mutabakatı Mikro kodu bazında yapılır. Sayım şablonunda küçük değişiklik gerekir. Seçilmeyenler: "Önce Mikro kartları ayrıştırılsın: canlıdan önce Mikro'da kartlar ERP kartlarıyla bire bir olacak şekilde bölünür; eşleme eski kodla kalır. Mikro'da ek iş ve stok virmanı gerekir." · "Mikro kartları zaten bire bir: mevcut eşleme yeterli, değişiklik gerekmez." |
| 3 | Sac ailelerinde kalınlık × en kombinasyonu çok olduğu için ürün kartı Excel'inde yalnız boş satır bırakıldı. Sac kartları nereden hazırlansın? | Yaygın ölçülerden ön doldur | Yaygın kalınlıklar ve standart en/plaka ölçüleri (1000×2000, 1250×2500, 1500×3000 …) ile aday satırlar üretilir; tutulmayanlar H ile işaretlenir. Satır sayısı çok olur. Seçilmeyenler: "Mikro sac kartlarından (Önerilen): BT'den Mikro stok kartı dışa aktarımı alınır (S-4), gerçekten tutulan sac ölçüleri oradan aktarılır." · "Siz yazın: boş satırlara ölçüleri satış/üretim sorumlusu yazar." |
| 4 | Mikro'da aynı firma için müşteri ve tedarikçi olarak iki ayrı cari kod (ör. 120.xx ve 320.xx) varsa, ERP'de aynı VKN tek cari olur (KIM-D61) ve bugün yalnız bir Mikro kodu saklanır (KIM-D60). İkinci kod ne olsun? | Serbest metin (yukarıda aynen) | ERP'de tek cari; cari kartında 120/320 gibi Mikro kodları için ayrı alanlar; Mikro'ya hangi kodun gönderileceği belge türüne (alış/satış) göre belirlenir. Sunulan seçenekler: "Rol başına Mikro kodu (Önerilen): cari hesabında müşteri kodu ve tedarikçi kodu ayrı tutulur; Mikro aktarımı satış belgesini müşteri koduna, alış belgesini tedarikçi koduna yazar. Ayrı bir geliştirme dilimi (migration) gerekir." · "Tek kod, Mikro'da birleştirin: ERP tek Mikro kodu tutar; ikinci kod yalnız açılış kaydında kalır. Canlıdan önce Mikro'da bu firmaların kartları tek koda birleştirilir." · "Mikro'da her firmaya tek kod: Mikro'da zaten her firma tek cari kodla tutuluyor; değişiklik gerekmez." |
| 4b | Cari kartında Mikro kodları için ayrı alanlar istendi (satışta 120'li, alışta 320'li kod). Bugünkü tek "Mikro cari kodu" alanı (KIM-D72) bu alanlarla nasıl birleşsin? | İki alan: satış ve alış (Önerilen) | Mevcut alan "Mikro satış (müşteri) kodu" olur, yanına "Mikro alış (tedarikçi) kodu" eklenir. Satış belgesi Mikro'ya satış koduyla, alış belgesi alış koduyla gider. Yalnız müşteri olan caride alış kodu boş kalır. Açılış dosyasında satırın rolü (Customer/Supplier) kodun hangi alana gideceğini belirler. Seçilmeyen: "Üç alan: genel + satış + alış: mevcut genel Mikro kodu kalır; satış ve alış kodu ayrıca girilir; boşsa Mikro'ya genel kod gider." |
| 5 | "Çelik hasır" ürün aile listesinde (19 aile, KIM-D66) yok. Çelik hasır da satılıyor mu, yeni aile olarak eklensin mi? | Evet, aile eklensin (Önerilen) | Çelik hasır için aile taslağı araştırılıp hazırlanır: hasır tipi (Q/R serisi), tel çapı, göz aralığı, panel ölçüsü, kalite, panel başına kg. Stok kg + adet. Taslak onaydan sonra ürün kartı Excel'ine eklenir. Seçilmeyen: "Hayır, şimdilik yok: grup adında kalır ama ilk kullanımda çelik hasır kartı açılmaz." |

## Kararlar

| No | Konu | Karar | Etkilenen yer |
|---|---|---|---|
| KIM-D89 | Ürün kodu grupları ve ön ekleri (DEC-PRD-004) | Ürün kartı hazırlık Excel'indeki ürünlerin kodu dört ana gruptan birinin ön eki ve sıra numarasıyla verilir: **SAC** = sac; **BRP** = boru ve profil; **INS** = inşaat demiri ve çelik hasır; **HAD** = hadde profili (HEA, HEB, IPE, NPU, NPI, köşebent, lama, silme, kare). Sinan "ıns" yazdı; kod ön ekleri yalnız Latin büyük harf kullandığı için INS olarak uygulanır. Uygulama ayrıntısı (geri alınabilir; cevapta yok): SAC sıcak/soğuk haddelenmiş rulo, kesilmiş sac/levha ve dilinmiş bantı (galvaniz ve boyalı dahil), BRP yuvarlak boru ile kare ve dikdörtgen kutu profili kapsar; "kare" kare demir olarak okunur; aile → grup eşlemesi hazırlık Excel'inde ön doldurulur; SAC dışındaki üç kod grubu ana veri yetkilisinin onayıyla açılır ve sıra numarasının biçimi mevcut kod grubu kuralıyla aynıdır. | Ürün kod grupları, ürün kartı içe aktarma, ürün kartı hazırlık Excel'i |
| KIM-D90 | Açılış sayımında ERP kartı (DEC-STK-007, YOL-D51, YOL-D54) | Mikro'daki bir stok kodu ERP'de birden çok karta karşılık gelebildiği için açılış sayım dosyasında her etiket ERP ürün kartıyla yazılır. Mikro stok kodu satırda yalnız karşılaştırma için kalır. Mikro ile toplam kg mutabakatı Mikro kodu bazında yapılır. Uygulama ayrıntısı (geri alınabilir, YOL-D54): sayım şablonuna ERP ürün kodu kolonu eklenir, eski kod kolonu karşılaştırma kolonu olur; mutabakat anahtarı dilimde belirlenir. | `contracts/migration/opening-templates-v1.json` (stock-opening-count), stok açılış partisi, mutabakat raporu |
| KIM-D91 | Sac kartlarının hazırlanması (KIM-D66, S-12) | Ürün kartı hazırlık Excel'inde sac aileleri yaygın kalınlık ve standart en/plaka ölçüleriyle aday satırlar olarak ön doldurulur; dolduran tutulmayanları H ile işaretler, eksik ölçüyü ekler. Ölçü listesi adaydır. Uygulama ayrıntısı (geri alınabilir): kartlar içe aktarılırken ana veri yetkilisi onaylar (KIM-D46'daki kg/m içe aktarma onayına benzetildi). | Ürün kartı hazırlık Excel'i |
| KIM-D92 | Mikro satış ve alış cari kodu (KIM-D60, KIM-D61, KIM-D72'yi genişletir) | ERP'de bir firma tek caridir. Cari hesabında (şirket bazında) iki Mikro kodu alanı bulunur: mevcut Mikro cari kodu alanı **Mikro satış (müşteri) kodu** olur, yanına **Mikro alış (tedarikçi) kodu** eklenir. Mikro aktarımı satış belgesini satış koduyla, alış belgesini alış koduyla gönderir. Yalnız tek rolü olan caride öbür alan boş kalabilir. Açılış dosyasında satırın rolü (Customer/Supplier) kodun hangi alana gideceğini belirler. Uygulama ayrıntısı (geri alınabilir; cevapta yok, K3 diliminin review'unda yeniden bakılır): her alan şirket içinde tekildir (KIM-D60'tan genişletildi); düzenleme KIM-D72'deki gibi doğrudan ve audit'lidir; her iki rolü tek satırda taşıyan açılış satırının kodu, izin adı ve ekran metinleri dilimde belirlenir. Ayrı bir cari diliminde yapılır (migration, K3). | Cari hesabı, cari kartı (C-03), cari açılış partisi, Mikro aktarımı (İP-17, S-3) |
| KIM-D93 | Çelik hasır ailesi (KIM-D66 ve KIM-D69'u genişletir) | Çelik hasır ilk kullanım ürünlerine eklenir. Aile alanları, değer listeleri ve standart ağırlıklar KIM-D66'daki gibi araştırılıp taslak olarak hazırlanır; üretim/satış sorumlusu düzeltir, Sinan onaylayıp yayımlar; onaysız yayımlanmaz. Kod grubu INS'tir (KIM-D89). Stok kg + adet tutulur (KIM-D66). | Ürün aile tanımları (S-2 eki), ürün kartı hazırlık Excel'i |

## Uygulama sırası

- KIM-D89 ve KIM-D91 ürün kartı hazırlık Excel'inde uygulanır (4 Aralık 2026); kod grupları ürün kartları içe
  aktarılmadan önce açılır.
- KIM-D90 stok açılış partisi diliminde (P2-b serisi) şablon ve parti değişikliğiyle yapılır.
- KIM-D92 ayrı cari dilimidir (migration, K3) ve Mikro aktarımıyla (İP-17) birlikte kullanılır.
- KIM-D93: çelik hasır aile taslağı hazırlanır ve Sinan'ın onayına sunulur.

## Sınırlar

- Çelik hasırın hangi tiplerinin tutulacağı, standart ağırlıkları ve kalitesi bu kararda seçilmedi; taslakla sorulur.
- Sac ölçü listesi adaydır; hangi ölçülerin tutulacağı doldurulan Excel'le belirlenir.
- KIM-D89 yalnız hazırlık Excel'indeki çelik ürün ailelerinin gruplarını seçer; hurda ve hizmet kartlarının kod grubu
  bu kararda seçilmedi.
- KIM-D92: bugün tek alandaki Mikro cari kodu "satış kodu" alanına geçer; yalnız tedarikçi olan carilerde bu kod 320'li
  bir alış kodudur. Bu kayıtların alış alanına nasıl taşınacağı (geri doldurma) migration diliminde Sinan'a sorulur.
- Mikro aktarım biçimi ve hesap eşlemesi S-3 (Mikro hesap eşleme şablonu) ve mali müşavir onayıyla belirlenir.
- Deployment, environment, secret, Settings aktivasyonu, grant/rol/Critical, production aktivasyonu, `OPEN-*` kapatma
  ve `.claude/settings.json` insan kapıları değişmedi.
