# Sinan Kararları — 14 Aralık 2026 (kasa tahsilat/tediye: izin, dört göz sırası, kapsam, belge serisi, onay izinleri, tahsilat reddi)

Bu belge önceki karar dosyalarını silmez; FNS-D206–FNS-D213'ü ekler. FNS-D204'ün ("Kasa tahsilat/tediye hareketi,
kasa bakiyesi ve günlük kasa raporu canlıdan önce yapılır. Hazırlayan ile onaylayan farklı kişidir. Silme yoktur;
düzeltme ters kayıtla yapılır." — açık PR #1386) uygulama ayrıntılarını bağlar. FNS-D11 (eksi bakiye engeli),
FNS-D22, FNS-D24, FNS-D34 (pasif kasaya hareket yok), FNS-D6 (her para birimi ayrı defter) aynen geçerlidir. FNS-D204 ve FNS-D200 açık PR #1386'dadır; bu dosya #1386'dan sonra merge edilir.

**Kaynak:** Sinan, 14 Aralık 2026, Claude oturumu `session_015Usc2qJqNNq6jssQU5j5zM`, soru kartları (K1–K4; K5–K6 aynı gün, ilk review bulguları üzerine; K7–K8 aynı gün, kodlama sırasında; K9 aynı gün, review bulgusu üzerine). "(Önerilen)"
işaretleri soranındır. Kart metinleri birebir alınmıştır.

## Soru ve cevaplar

| # | Soru | Cevap | Seçilen seçeneğin açıklaması |
|---|---|---|---|
| K1 | Kasa tahsilat/tediye (FNS-D204) · Yeni kasa hareketleri hangi izinlerle yapılsın? (Atama/grant yine ayrıca sizin onayınızla.) | Banka izinleri kullanılsın | Banka tahsilat/ödeme izni olan kasadan da işlem yapar; daha hızlı, ama banka ve kasa sorumluluğu ayrılamaz. (Seçilmeyen: "Ayrı kasa izinleri, kritik (Önerilen)": Kasa tahsilat ve kasa ödeme için ayrı taslak/onay/kayıt izinleri; kasa ana kaydı gibi (FNS-D33) kritik sayılır; banka yetkisi olan kasaya otomatik erişmez.) |
| K2 | Kasa tahsilatında dört göz nasıl işlesin? (Hazırlayan ile onaylayan farklı kişi; FNS-D204.) | Önce kayıt, sonra onay | Kasiyer parayı alınca kaydeder, bakiye hemen değişir; ikinci kişi sonra onaylar, reddederse ters kayıt yapılır. (Seçilmeyen: "Önce onay, sonra kayıt (Önerilen)": Ödemelerdeki gibi: taslak → başka kişi onaylar → kayıt; onaylanana kadar para kasada görünmez, bakiye ve cari etkilenmez.) |
| K3 | Dört göz ve ters kayıt kuralı virman ve masraf ödemelerine de uygulansın mı? (Bugün kasa virmanı tek kişiyle yapılıyor; virman ve masraf ödemesinin ters kaydı yok.) | Hepsi canlıdan önce | Virman ve masraf ödemesi de dört gözlü ve ters kayıtlı; büyük iş, 24 Aralık'a yetişme riski yüksek. (Seçilmeyen: "Canlıda yalnız tahsilat/tediye (Önerilen)": 24 Aralık'a yetişir; virman ve masraf ödemesine dört göz ve ters kayıt canlı sonrası eklenir.) |
| K4 | Kasa tahsilat ve ödeme belgeleri hangi numara serisini kullansın? | Ayrı kasa serisi (Önerilen) | Kasa tahsilat ve kasa ödeme kendi serileriyle numaralanır; kasa defteri ve sayımda kolay izlenir. (Seçilmeyen: "Banka serisiyle ortak": Tahsilat ve ödeme numarası banka/kasa ayrımı olmadan tek seriden gelir.) |
| K5 | Kasa virmanı ve masraf ödemesinde dört göz hangi sırayla işlesin? (Kasa tahsilatında 'önce kayıt, sonra onay' seçtiniz; bu soru yalnız virman ve masraf ödemesi için.) | Önce kayıt, sonra onay | Tahsilattaki gibi: kaydeden yapar, bakiye hemen değişir; ikinci kişi sonra onaylar, reddederse ters kayıt. (Seçilmeyen: "Önce onay, sonra kayıt (Önerilen)": Bugünkü masraf ödemesi gibi: taslak → başka kişi onaylar → kayıt; onaylanana kadar bakiye değişmez, para çıkmadan kontrol edilir.) |
| K6 | 'Kayıttan sonra onay' (kasa tahsilatı) ve virman onayı için bugün uygun bir izin yok. Hangisi olsun? (Atama/grant yine sizin onayınızla.) | Yeni onay izinleri açılsın (Önerilen) | Tahsilat onayı ve virman onayı için iki yeni izin adı; ad ve rol ataması grant kartında size sorulur; banka ve kasa için ortak (FNS-D206 gibi). (Seçilmeyen: "Ters kayıt onay iznini kullan": Yeni izin açılmaz; tahsilatı bugün ters kayıt onaylayabilen kişi onaylar; virman için de mevcut bir onay izni seçilir; anlam karışabilir.) |
| K7 | Kasa tahsilatı kaydedildikten sonra onaylayan reddederse ters kayıt nasıl yazılsın? (Bugünkü ters kayıt öneren ≠ onaylayan ister; retteyse tek karar veren var.) | Ret kendi ters kaydını yazar (Önerilen) | Reddeden kişi kararı verir, sistem ayrı bir 'tahsilat reddi' ters kaydı yazar; denetim izinde kaydeden ve reddeden ayrı görünür; üçüncü kişi gerekmez. (Seçilmeyen: "Üçüncü kişi onaylasın": Reddeden ters kaydı önerir, üçüncü bir kişi onaylayınca ters kayıt yazılır; daha sıkı ama küçük ekipte beklemeye yol açar.) |
| K8 | Faturaya/açık kaleme dağıtılmış bir kasa tahsilatı reddedilirse ne olsun? | Önce dağıtım geri alınsın (Önerilen) | Ters kayıttaki mevcut kural: dağıtım varken ret engellenir; kullanıcı dağıtımı kaldırır, sonra reddeder. (Seçilmeyen: "Ret dağıtımı otomatik kaldırsın": Reddedince dağıtım da ters kayıtla kaldırılır; tek adım ama faturaların açık bakiyesi sessizce değişir.) |
| K9 | Virman veya masraf ödemesi kaydedildikten sonra onaylayan reddederse ters kayıt nasıl yazılsın? (Kasa tahsilatı için 'ret kendi ters kaydını yazar' seçtiniz.) | Tahsilattaki gibi (Önerilen) | Reddeden kararı verir, sistem ayrı bir 'ret' ters kaydı yazar; üçüncü kişi gerekmez; kaydeden ve reddeden denetim izinde ayrı görünür. (Seçilmeyen: "Üçüncü kişi onaylasın": Reddeden ters kaydı önerir, üçüncü bir kişi onaylayınca yazılır; para çıkışı olduğu için daha sıkı, ama bekleme doğurur.) |

## Kararlar

| No | Konu | Karar | Etkilenen yer |
|---|---|---|---|
| FNS-D206 | Kasa hareketi izinleri (K1) | Kasa tahsilat ve kasa ödeme, mevcut manuel tahsilat (`finance.manual-receipt.*`) ve manuel banka ödemesi (`finance.manual-bank-payment.*`) izinleriyle yapılır; kasa için yeni izin adı açılmaz. Bu izne sahip kullanıcı, işlemi onaylı ve aktif kasalarda da yapar; kasa bazında ayrı yetki kapsamı yoktur. Banka ve kasa sorumluluğu izin düzeyinde ayrılmaz (Sinan bu sonucu bilerek seçti). İstisna FNS-D210'daki iki yeni onay iznidir. Kasa ana kaydı izinleri (FNS-D33) değişmez. Grant ve rol ataması insan kapısıdır. | Finans tahsilat ve ödeme |
| FNS-D207 | Kasa tahsilatında dört göz sırası (K2) | Kasa tahsilatı önce kaydedilir; kasa bakiyesi ve cari kayıtla birlikte değişir; FNS-D11 eksi bakiye engeli kayıt anında uygulanır. Ardından kaydedenden farklı bir kişi onaylar. Onaylayan reddederse tahsilat ters kayıtla geri alınır; silme yoktur. Onay bekleyen tahsilatın listede ve Onaylarım'da görünmesi uygulama ayrıntısıdır (geri alınabilir). Kasa ödemesi (tediye) için mevcut ödeme sırası sürer: taslak → farklı kişinin onayı → kayıt (mevcut kural; kartta ayrıca sorulmadı). | Kasa tahsilatı, Onaylarım |
| FNS-D208 | Dört göz ve ters kayıt kapsamı ve sırası (K3, K5) | Canlıdan önce kasa virmanına ve masraf ödemesine de hazırlayan ≠ onaylayan kuralı ve ters kayıtla düzeltme eklenir. Bugün tek kişiyle yapılan virman ve ters kaydı olmayan masraf ödemesi bu kurala geçer. Sıra (K5): virman ve masraf ödemesi önce kaydedilir, kasa/banka bakiyesi hemen değişir; ardından kaydedenden farklı bir kişi onaylar; reddederse işlem ters kayıtla geri alınır. Bu, bugünkü masraf ödemesi sırasını (taslak → onay → kayıt) değiştirir. FNS-D11 eksi bakiye engeli kayıt anında uygulanır. | Virman, masraf ödemesi |
| FNS-D209 | Kasa belge serisi (K4) | Kasa tahsilatı ve kasa ödemesi banka serisinden ayrı, kendi belge numarası serileriyle numaralanır. | Belge numaralama (KIM-D53) |
| FNS-D210 | Kayıt sonrası onay izinleri (K6) | Kayıttan sonra onay için iki yeni izin adı açılır: tahsilat onayı (izin adı banka ve kasa tahsilatı için ortaktır; banka tahsilatının akışı bu kararla değişmez) ve virman onayı. Masraf ödemesinin kayıt sonrası onayı mevcut masraf ödemesi onay iznini kullanır (masraf ödemesinde onay izni zaten vardır; kartta ayrıca sorulmadı). Kod izin adlarını önerir; izin adları ve rol ataması Sinan'ın onayıyla etkinleşir; grant insan kapısıdır (grant kartında `NEEDS-SINAN`). | Finans izinleri, Onaylarım |
| FNS-D211 | Tahsilat reddinin kaydı (K7) | Kaydedilmiş kasa tahsilatını onaylayan reddederse sistem ayrı bir "tahsilat reddi" ters kaydı yazar. Karar tek kişinin (reddedenin) kararıdır; üçüncü kişi onayı aranmaz. Denetim izinde kaydeden ve reddeden ayrı görünür; reddeden kaydedenle aynı kişi olamaz. Ters kaydın eksi bakiye engeli (FNS-D11) uygulanır; bu yüzden tahsil edilen para kasadan çıkmışsa ret kaydedilemez ve tahsilat onay bekler durumda kalır. Mevcut ters kayıt önerisi (öneren ≠ onaylayan) akışı diğer ters kayıtlar için değişmez. | Kasa tahsilatı, ters kayıt |
| FNS-D212 | Dağıtılmış tahsilatın reddi (K8) | Faturaya veya açık kaleme dağıtılmış bir tahsilat, dağıtım geri alınmadan reddedilemez; ters kayıttaki mevcut dağıtım kuralı aynen uygulanır. Ret dağıtımı kendiliğinden kaldırmaz. | Kasa tahsilatı, dağıtım |
| FNS-D213 | Virman ve masraf ödemesi reddinin kaydı (K9) | Kaydedilmiş virmanı veya masraf ödemesini onaylayan reddederse, FNS-D211'deki gibi sistem ayrı bir "ret" ters kaydı yazar; üçüncü kişi onayı aranmaz; kaydeden ve reddeden denetim izinde ayrı görünür ve aynı kişi olamaz (FNS-D204). | Virman, masraf ödemesi |

## Sınırlar

- `NEEDS-SINAN` (grant kartında): FNS-D210'un iki yeni izin adı ve rol ataması; ayrıca
  `finance.expense-payment.approve` izninin artık kayıttan sonra verilen onay için kullanılmasının teyidi.
- Seri ön eki ve biçimi KIM-D53 belge numarası kuralıyla yapılandırılır; bu dosya ön ek seçmez.
- Eşik veya tutar sınırı yoktur; dört göz her tutarda uygulanır (FNS-D204). Kasa sayımı ve gün sonu bu dosyanın
  kapsamında değildir.
- Mikro aktarım dosyasına (FNS-D200, İP-17) kasa hareketlerinin girip girmeyeceği bu dosyada karara bağlanmadı.
- FNS-D206–FNS-D213 para, yetki ve şema değiştiren K3 kod dilimleridir; iki bağımsız exact-head review ister. Bu dosya
  kodu değiştirmez; hiçbir `OPEN-*` kapatmaz.
- İnsan kapıları değişmez: deployment, environment, secret, Settings etkinleştirme, grant/rol/Critical, production
  aktivasyonu, `OPEN-*` kapatma ve `.claude/settings.json`.
