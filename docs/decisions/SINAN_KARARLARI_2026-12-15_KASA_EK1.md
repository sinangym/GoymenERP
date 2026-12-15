# Sinan Kararları — 15 Aralık 2026 (Kasa EK1: ileri tarih kapsamı)

Bu belge önceki karar dosyalarını silmez; FNS-D217'yi ekler. `SINAN_KARARLARI_2026-12-14_KASA.md` içindeki
FNS-D206–FNS-D216 aynen geçerlidir; FNS-D217 yalnız FNS-D216'nın kapsamını genişletir.

**Kaynak:** Sinan, 15 Aralık 2026, Claude Code oturumu `session_015Usc2qJqNNq6jssQU5j5zM` kart cevabı. Soru PR #1423'ün ikinci K3 review'undaki P2-1 bulgusundan doğdu
(yorum 7732723486). "(Önerilen)" işareti soranındır; seçenekler açıklamalarıyla aşağıdadır.

## Soru ve cevaplar

| # | Soru | Cevap | Seçilen seçeneğin açıklaması |
|---|---|---|---|
| K13 | Kasa defterine iki yol daha yazıyor: nakit masraf ödemesi ve kasa hareketinin ters kaydı (ters kayıt önerisi). İkisi de bugün ileri tarih alabiliyor (ör. bugün 15 Aralık iken 28 Aralık tarihli nakit masraf kaydedilebiliyor ve kasa bakiyesi erken düşüyor). FNS-D216 ('Kasada ileri tarih yok') bunlara da uygulansın mı? | **Kasaya yazan her işlem (Önerilen)** | Nakit masraf ödemesi ve kasa hareketinin ters kaydı da kayıt anındaki şirket iş gününden ileri tarih alamaz; ileri tarih reddedilir. Banka tarafı değişmez. (Seçilmeyenler: "Yalnız masraf ödemesi eklensin": Nakit masraf ödemesi ileri tarih alamaz; ters kayıt önerisi bugünkü gibi seçilen tarihle kalır. "Kararın lafzı kalsın": Yalnız kasa tahsilatı, kasa ödemesi ve kasa virmanı; nakit masraf ve ters kayıt ileri tarihli olabilir.) |

## Kararlar

| No | Konu | Karar | Etkilenen yer |
|---|---|---|---|
| FNS-D217 | Kasada ileri tarihin kapsamı (K13) | FNS-D216 kasa defterine hareket yazan her işleme uygulanır: kasa tahsilatı, kasa ödemesi, kasa virmanı, nakit masraf ödemesi ve kasa hareketinin ters kaydı (ters kayıt önerisi ve ret ters kaydı dahil). Bu işlemler kayıt anındaki şirket iş gününden ileri tarihle kaydedilemez; ileri tarih reddedilir. Banka hareketlerinin tarih kuralı değişmez. Kontrolün hangi adımlarda (taslak, kayıt, öneri, onay) yapıldığı uygulama ayrıntısıdır (geri alınabilir); para kaydı ileri tarihle hiçbir adımda oluşmaz. | Kasa tahsilatı, kasa ödemesi, virman, masraf ödemesi, ters kayıt |

## Sınırlar

- Banka hareketlerinin tarih kuralı, kasa ana kaydı izinleri ve FNS-D206–FNS-D216'nın geri kalanı değişmez.
- Grant/rol ataması, deployment, environment, secret, Settings etkinleştirme, Critical, production, `OPEN-*` kapatma ve
  `.claude/settings.json` insan kapıları aynen sürer.
- FNS-D217 para ve tarih kuralı değiştiren bir K3 kod dilimidir; uygulayan PR iki bağımsız exact-head review ister.
