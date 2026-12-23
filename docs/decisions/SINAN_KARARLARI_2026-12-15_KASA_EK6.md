# Sinan Kararları — 15 Aralık 2026 (Kasa EK6: kural öncesi masraf ödemeleri, ret yetkisi, banka kanıtı)

Bu belge önceki karar dosyalarını silmez; FNS-D232–FNS-D234'ü ekler. FNS-D206–FNS-D231
(`SINAN_KARARLARI_2026-12-14_KASA.md`, `…_2026-12-15_KASA_EK1.md` … `…_EK5.md`) aynen geçerlidir. Bu kararlar EK5'in
(`SINAN_KARARLARI_2026-12-15_KASA_EK5.md`, #1447) Sınırlar bölümündeki üç `NEEDS-SINAN` maddesini kapatır: kural günü
kaydedilmemiş masraf ödemelerinin sırası, kayıt sonrası reddi kimin yapamayacağı, retten sonra banka kanıtı.

**Kaynak:** Sinan, 15 Aralık 2026, Claude Code oturumu `session_015Usc2qJqNNq6jssQU5j5zM` kart cevapları. Sorular #1445
(masraf ödemesi dört göz) ve #1441 (virman dört göz) incelemelerinde açık kalan noktalardan doğdu. "(Önerilen)" işareti
soranındır; seçenekler açıklamalarıyla aşağıdadır.

## Soru ve cevaplar

| # | Soru | Cevap | Seçilen seçeneğin açıklaması |
|---|---|---|---|
| K29 | Masraf dört göz (#1445): kural gününde zaten var olan taslak ve "onaylı ama kaydedilmemiş" masraf ödemeleri hangi sırayı izlesin? (Bugün kod eski sırayı uyguluyor; NEEDS-SINAN.) | **Eski sırada kalsın (Önerilen)** | Onay → kayıt. Mevcut satırlar bozulmaz; yeni oluşturulanlar "önce kayıt, sonra onay" izler. (Seçilmeyen: "Yeni sıraya geçsin": Taslaklar da önce kayıt sonra onaya geçer; onaylı-kaydedilmemişler için ayrıca geçiş kuralı gerekir.) |
| K30 | Masraf ödemesini kaydettikten sonra REDDETME kararında, hazırlayan (ve revize eden) da dışlansın mı? (FNS-D231 yalnız onayı kapsıyor; bugün kod hazırlayanın reddini de engelliyor.) | **Evet, onaydaki gibi (Önerilen)** | Reddeden; kaydeden, hazırlayan ve revize edenden farklı olur. Bugünkü kod davranışı kalıcı olur. (Seçilmeyen: "Hayır, yalnız kaydeden dışlansın": Hazırlayan kendi hazırladığı ödemeyi reddedebilir; kod gevşetilir.) |
| K31 | Banka kaynaklı masraf/virman reddinde ters kayıt için banka kanıtı (ekstre satırı/dekont) gereksin mi? | **Şimdi zorunlu değil (Önerilen)** | Ret ters kaydı kanıtsız yazılır; ekstre eşleştirme dilimi gelince ters kayıt da eşleşmeye düşer. (Seçilmeyen: "Zorunlu olsun": Banka reddi, kanıt eklenmeden yapılamaz; ret ekranına kanıt alanı ve doğrulama eklenir.) |

## Kararlar

| No | Konu | Karar | Etkilenen yer |
|---|---|---|---|
| FNS-D232 | Kural günü kaydedilmemiş masraf ödemeleri (K29) | "Önce kayıt, sonra onay" sırası (FNS-D208; ret FNS-D213) yalnız kural yürürlüğe girdikten sonra hazırlanan masraf ödemelerine uygulanır. Kural günü var olan taslaklar ve eski düzende onaylanmış ama kaydedilmemiş ödemeler eski "önce onay, sonra kayıt" sırasıyla tamamlanır; hiçbiri silinmez, kendiliğinden onaylanmaz veya yeni sıraya taşınmaz. Hangi satırın eski sırada olduğunun nasıl işaretlendiği uygulama ayrıntısıdır (geri alınabilir). | Masraf ödemesi, geçiş |
| FNS-D233 | Kayıt sonrası masraf ödemesinin reddi (K30) | Kayıt sonrası masraf ödemesini reddeden kişi; kaydeden, hazırlayan ve taslağı değiştirenlerden (FNS-D118 hazırlayan tanımı) farklıdır. Onaydaki kural (FNS-D231) rette de aynen geçerlidir. | Masraf ödemesi, dört göz |
| FNS-D234 | Banka kaynaklı retlerde banka kanıtı (K31) | Banka kaynaklı masraf ödemesi ve virman reddinde ret günü yazılan banka ters kaydı için banka kanıtı (ekstre satırı/dekont) şimdilik zorunlu değildir; ret kanıtsız yazılır. Banka ekstresi eşleştirme dilimi geldiğinde bu ters kayıtlar da eşleştirilecek hareketler arasına girer. | Masraf ödemesi (banka), virman, banka ekstresi eşleştirme |

## Sınırlar

- `NEEDS-SINAN` (açık, karar değil):
  - Ret ters kaydının belge numarası serisi.
  - Eski virmanlarda "kural öncesi" görünümü (EK3/EK4'ten açık).
  - Günlük kasa/banka raporunda (H-3) kendi hesaplar arası virmanın toplamda nasıl gösterileceği (yeni açık nokta: #1440
    günlük rapor incelemesinden; Sinan'a sorulacaklar listesinde).
  - `finance.expense-payment.approve`, `finance.cash-transfers.approve`, `finance.manual-receipt.approve` ve hazine bakiyesi
    okuma yetkilerinin kimlere verileceği (grant).
- FNS-D234 banka ekstresi eşleştirmesinin kurallarını (tolerans, eşleşme anahtarı, otomatik/manuel) belirlemez; o dilimin
  kendi kararıdır.
- Sıra: bu dosya EK5'e (#1447) atıf yapar; trene EK3 → EK4 → EK5 → EK6 sırasıyla girer.
- Grant/rol ataması, deployment, environment, secret, Settings etkinleştirme, Critical, production, `OPEN-*` kapatma ve
  `.claude/settings.json` insan kapıları aynen sürer.
