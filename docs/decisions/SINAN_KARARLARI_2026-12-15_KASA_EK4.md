# Sinan Kararları — 15 Aralık 2026 (Kasa EK4: reddedilen bozdurmanın defter değeri önerisi, ters fiş dilimi)

Bu belge önceki karar dosyalarını silmez; FNS-D226 ve FNS-D227'yi ekler. FNS-D206–FNS-D225
(`SINAN_KARARLARI_2026-12-14_KASA.md`, `…_2026-12-15_KASA_EK1.md`, `…_EK2.md`, `…_EK3.md`) aynen geçerlidir. FNS-D226,
EK3 Sınırlar'daki "reddedilen döviz bozdurmanın bekleyen defter değeri önerisi" `NEEDS-SINAN` maddesini kapatır.

**Kaynak:** Sinan, 15 Aralık 2026, Claude Code oturumu `session_015Usc2qJqNNq6jssQU5j5zM` kart cevapları. Sorular #1441
(virman dört göz) iki bağımsız K3 review bulgularından doğdu. "(Önerilen)" işareti soranındır; seçenekler açıklamalarıyla
aşağıdadır.

## Soru ve cevaplar

| # | Soru | Cevap | Seçilen seçeneğin açıklaması |
|---|---|---|---|
| K23 | Bir döviz bozdurma virmanı reddedildikten sonra, ona ait henüz karar verilmemiş (bekleyen) defter değeri önerisi ne olsun? | **Kapansın, yenisi açılamasın (Önerilen)** | Reddedilen bozdurmanın bekleyen önerisi onaylanamaz; ret anında 'işlem reddedildi' gerekçesiyle kapanır ve o virman için yeni öneri açılamaz. İşlem hiç yapılmamış gibi sonuçlanır; muhasebeye gereksiz fiş gitmez. (Seçilmeyen: "Onaylanabilsin, sonra karşı kayıt": Bekleyen öneri retten sonra da onaylanabilir; onaylanırsa sistem hemen ona da karşı kayıt yazar. Daha esnek ama muhasebeye birbirini sıfırlayan iki fiş gider.) |
| K24 | Virman/bozdurma reddinin muhasebeye gidecek ters fişi için Muhasebe tarafının bu olayı alması henüz yazılmadı. Nasıl ilerleyelim? | **Canlı öncesi ayrı dilim (Önerilen)** | Virman onayı şimdi trene girer; Muhasebe'nin ters fiş taslağı oluşturması hemen arkasından ayrı bir dilimde yapılır ve canlıya geçiş kapısına bağlanır. Canlıdan önceki test kayıtlarının olayları için tek seferlik yeniden okuma eklenir. (Seçilmeyen: "Aynı PR'da bitsin": Virman onayı PR'ı Muhasebe tarafı da yazılıp test edilene kadar bekler; tek parçada tamamlanır ama trene girişi 1–2 gün gecikir.) |

## Kararlar

| No | Konu | Karar | Etkilenen yer |
|---|---|---|---|
| FNS-D226 | Reddedilen bozdurmanın bekleyen defter değeri önerisi (K23) | Döviz bozdurma virmanı reddedildiğinde, ona ait karar verilmemiş defter değeri önerisi ret kaydıyla aynı işlemde "işlem reddedildi" gerekçesiyle kapanır ve onaylanamaz; reddedilmiş virman için yeni defter değeri önerisi açılamaz. Onaylanmış defter değeri için FNS-D223 karşı kaydı aynen geçerlidir. | Döviz bozdurma, defter değeri |
| FNS-D227 | Ret ters fişinin Muhasebe tarafı (K24) | Virman ve bozdurma reddinin ters olaylarını (FNS-D220/D221/D223) Muhasebe'nin ters fiş taslağına çevirmesi, virman onayı dilimini bekletmeden hemen arkasından ayrı bir dilimde yapılır ve canlıya geçiş kapısına bağlıdır: bu dilim bitmeden canlıya geçilmez. Dilim, canlıdan önce yayımlanmış ret olaylarını tek seferlik yeniden okur; hiçbir ret olayı kaybolmaz. | Virman, döviz bozdurma, Muhasebe, canlıya geçiş kapısı |

## Sınırlar

- EK3 Sınırlar'daki diğer `NEEDS-SINAN` maddeleri (banka kaynaklı masraf ödemesi, retten sonra banka kanıt/ekstre eşleşmesi,
  ret ters kaydının belge numarası, eski virmanlarda "kural öncesi" görünümü, masraf ödemesinde onaylanmış fişin reddi) açık kalır.
- Grant/rol ataması, deployment, environment, secret, Settings etkinleştirme, Critical, production, `OPEN-*` kapatma ve
  `.claude/settings.json` insan kapıları aynen sürer.
