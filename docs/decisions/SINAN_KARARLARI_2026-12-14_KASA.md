# Sinan Kararları — 14 Aralık 2026 (kasa tahsilat/tediye: izin, dört göz sırası, kapsam, belge serisi)

Bu belge önceki karar dosyalarını silmez; FNS-D206–FNS-D209'u ekler. FNS-D204'ün ("Kasa tahsilat/tediye hareketi,
kasa bakiyesi ve günlük kasa raporu canlıdan önce yapılır. Hazırlayan ile onaylayan farklı kişidir. Silme yoktur;
düzeltme ters kayıtla yapılır." — açık PR #1386) uygulama ayrıntılarını bağlar. FNS-D11 (eksi bakiye engeli),
FNS-D22, FNS-D24, FNS-D34 (pasif kasaya hareket yok), FNS-D6 (her para birimi ayrı defter) aynen geçerlidir.

**Kaynak:** Sinan, 14 Aralık 2026, Claude oturumu `session_015Usc2qJqNNq6jssQU5j5zM`, soru kartları. "(Önerilen)"
işaretleri soranındır. Kart metinleri birebir alınmıştır.

## Soru ve cevaplar

| # | Soru | Cevap | Seçilen seçeneğin açıklaması |
|---|---|---|---|
| K1 | Kasa tahsilat/tediye (FNS-D204) · Yeni kasa hareketleri hangi izinlerle yapılsın? (Atama/grant yine ayrıca sizin onayınızla.) | Banka izinleri kullanılsın | Banka tahsilat/ödeme izni olan kasadan da işlem yapar; daha hızlı, ama banka ve kasa sorumluluğu ayrılamaz. (Seçilmeyen: "Ayrı kasa izinleri, kritik (Önerilen)": Kasa tahsilat ve kasa ödeme için ayrı taslak/onay/kayıt izinleri; kasa ana kaydı gibi (FNS-D33) kritik sayılır; banka yetkisi olan kasaya otomatik erişmez.) |
| K2 | Kasa tahsilatında dört göz nasıl işlesin? (Hazırlayan ile onaylayan farklı kişi; FNS-D204.) | Önce kayıt, sonra onay | Kasiyer parayı alınca kaydeder, bakiye hemen değişir; ikinci kişi sonra onaylar, reddederse ters kayıt yapılır. (Seçilmeyen: "Önce onay, sonra kayıt (Önerilen)": Ödemelerdeki gibi: taslak → başka kişi onaylar → kayıt; onaylanana kadar para kasada görünmez, bakiye ve cari etkilenmez.) |
| K3 | Dört göz ve ters kayıt kuralı virman ve masraf ödemelerine de uygulansın mı? (Bugün kasa virmanı tek kişiyle yapılıyor; virman ve masraf ödemesinin ters kaydı yok.) | Hepsi canlıdan önce | Virman ve masraf ödemesi de dört gözlü ve ters kayıtlı; büyük iş, 24 Aralık'a yetişme riski yüksek. (Seçilmeyen: "Canlıda yalnız tahsilat/tediye (Önerilen)": 24 Aralık'a yetişir; virman ve masraf ödemesine dört göz ve ters kayıt canlı sonrası eklenir.) |
| K4 | Kasa tahsilat ve ödeme belgeleri hangi numara serisini kullansın? | Ayrı kasa serisi (Önerilen) | Kasa tahsilat ve kasa ödeme kendi serileriyle numaralanır; kasa defteri ve sayımda kolay izlenir. (Seçilmeyen: "Banka serisiyle ortak": Tahsilat ve ödeme numarası banka/kasa ayrımı olmadan tek seriden gelir.) |

## Kararlar

| No | Konu | Karar | Etkilenen yer |
|---|---|---|---|
| FNS-D206 | Kasa hareketi izinleri (K1) | Kasa tahsilat ve kasa ödeme, mevcut manuel tahsilat ve manuel banka ödemesi izinleriyle yapılır; kasa için yeni izin adı açılmaz. Bu izne sahip kullanıcı, işlemi kendi yetkili olduğu onaylı ve aktif kasalarda da yapar. Banka ve kasa sorumluluğu izin düzeyinde ayrılmaz (Sinan bu sonucu bilerek seçti). Kasa ana kaydı izinleri (FNS-D33) değişmez. Grant ve rol ataması insan kapısıdır. | Finans tahsilat ve ödeme |
| FNS-D207 | Kasa tahsilatında dört göz sırası (K2) | Kasa tahsilatı önce kaydedilir; kasa bakiyesi ve cari kayıtla birlikte değişir. Ardından kaydedenden farklı bir kişi onaylar. Onaylayan reddederse tahsilat ters kayıtla geri alınır; silme yoktur. Onay bekleyen tahsilat listede ve Onaylarım'da görünür. Kasa ödemesi (tediye) için mevcut ödeme sırası sürer: taslak → farklı kişinin onayı → kayıt. | Kasa tahsilatı, Onaylarım |
| FNS-D208 | Dört göz ve ters kayıt kapsamı (K3) | Canlıdan önce kasa virmanına ve masraf ödemesine de hazırlayan ≠ onaylayan kuralı ve ters kayıtla düzeltme eklenir. Bugün tek kişiyle yapılan virman ve ters kaydı olmayan masraf ödemesi bu kurala geçer. Ayrıntılı sıra (önce onay mı önce kayıt mı) virman ve masraf ödemesinde mevcut ödeme sırasıyla aynıdır: taslak → farklı kişinin onayı → kayıt; düzeltme ters kayıtla. | Virman, masraf ödemesi |
| FNS-D209 | Kasa belge serisi (K4) | Kasa tahsilatı ve kasa ödemesi banka serisinden ayrı, kendi belge numarası serileriyle numaralanır. | Belge numaralama (KIM-D53) |

## Sınırlar

- FNS-D208'deki "taslak → farklı kişinin onayı → kayıt" sırası virman ve masraf ödemesi için uygulama ayrıntısıdır
  (mevcut ödeme sırasının devamı); Sinan farklı bir sıra isterse tek satırla değiştirebilir.
- Seri ön eki ve biçimi KIM-D53 belge numarası kuralıyla yapılandırılır; bu dosya ön ek seçmez.
- Eşik veya tutar sınırı yoktur; dört göz her tutarda uygulanır (FNS-D204). Kasa sayımı ve gün sonu (OPEN-009) bu
  dosyanın kapsamında değildir; OPEN-009 açık kalır.
- Mikro aktarım dosyasına (FNS-D200, İP-17) kasa hareketlerinin girip girmeyeceği bu dosyada karara bağlanmadı.
- FNS-D207 ve FNS-D208 para ve şema değiştiren K3 kod dilimleridir; iki bağımsız exact-head review ister. Bu dosya
  kodu değiştirmez; hiçbir `OPEN-*` kapatmaz.
- İnsan kapıları değişmez: deployment, environment, secret, Settings etkinleştirme, grant/rol/Critical, production
  aktivasyonu, `OPEN-*` kapatma ve `.claude/settings.json`.
