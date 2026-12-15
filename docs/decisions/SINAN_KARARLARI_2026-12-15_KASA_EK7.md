# Sinan Kararları — 15 Aralık 2026 (Kasa EK7: muhasebe ters fiş dilimi — kapalı dönem, kesinleşmemiş asıl fiş, onaylayan, GM sınırı, ERP muhasebe fişi numarası)

Bu belge önceki karar dosyalarını silmez; FNS-D235–FNS-D239'u ekler. FNS-D206–FNS-D234
(`SINAN_KARARLARI_2026-12-14_KASA.md`, `…_2026-12-15_KASA_EK1.md` … `…_EK6.md`) aynen geçerlidir. Bu kararlar FNS-D227 ve
FNS-D229'daki canlı öncesi Muhasebe dilimini (virman, döviz ve masraf ödemesi reddinin karşı olayından ters fiş üretimi)
uygulanabilir kılar ve EK6 Sınırlar'daki "Ret ters kaydının belge numarası serisi" `NEEDS-SINAN` maddesini kapatır. FNS-D112 ve FNS-D136
aynen geçerlidir; FNS-D235 ve FNS-D238 bunları bu dilime uygular.

**Kaynak:** Sinan, 15 Aralık 2026, Claude Code oturumu `session_015Usc2qJqNNq6jssQU5j5zM` kart cevapları. Sorular, FNS-D227/D229
dilimi için çıkarılan karar kapsam listesinde kararı olmayan noktalardan doğdu. "(Önerilen)" işareti soranındır; seçenekler
açıklamalarıyla aşağıdadır.

**K36 düzeltmesi:** K36'nın ilk kartı yanlış bir öncüle dayanıyordu: "Muhasebede mevcut ters fişlerin kullandığı seri"
diye bir şey yoktur. ERP'de muhasebe fişinin numarası veya serisi yoktur; muhasebe fişi numarası Mikro aktarımından sonra
ERP'ye geri yazılır (FNS-D138). Soru aynı oturumda doğru öncülle yeniden soruldu (K36-D). Sinan K36-D cevabından hemen sonra
"Erp numara verisn olacaktı" yazdı; kapsam sorusuna (K36-E) serbest metinle cevap verdi. FNS-D239'un muhasebe fişi numarası kısmı
yalnız K36-E cevabına dayanır; K36 ve K36-D'nin muhasebe fişi numarasına ilişkin kısmı kayıt için aşağıda durur ve karar
üretmez. Kasa/banka ters kaydının görünümü (asıl hareketin numarası altında) K36 ve K36-D'de aynı seçilmiştir; Sinan'ın
düzeltmesi K36-D'nin seçilmeyen muhasebe fişi serisi seçeneğine yöneliktir ve K36-E bu görünümü değiştirmez.
Kapsam ("asıl ve ters", tüm muhasebe fişleri): K36-E'deki "bunlar" + düzeltmenin yöneldiği K36-D seçeneği ("Tüm muhasebe
fişleri (asıl ve ters)"). K36-E'nin "(Önerilen)" seçeneği seçilmiş sayılmaz; onun "Mikro no da saklansın" kısmı açık kalır.

## Soru ve cevaplar

| # | Soru | Cevap | Seçilen seçeneğin açıklaması |
|---|---|---|---|
| K32 | Muhasebe ters fişi (FNS-D227/D229): ret gününün dönemi muhasebede kapalıysa ne olsun? (FNS-D112: dönem kendiliğinden açılmaz.) | **Beklesin, muhasebeci açık tarih seçsin (Önerilen)** | Ters fiş 'şu dönem kapalı' uyarısıyla bekler; muhasebeci açık bir dönem/tarih seçerek öneriyi oluşturur, sonra başka kişi onaylar. (Seçilmeyen: "İlk açık döneme otomatik düşsün": Sistem ret gününden sonraki ilk açık dönemin ilk gününe tarihler; muhasebeci seçmez.) |
| K33 | Reddedilen işlemin asıl muhasebe fişi henüz kesinleşmemişse (taslakta ya da hiç hazırlanmamış) ne olsun? | **Asıl fiş kesinleşince ters öneri gelsin (Önerilen)** | Karşı olay bekletilir; asıl fiş kesinleştiği an ters fiş önerisi kendiliğinden oluşur ve onaya düşer. Kayıt silinmez. (Seçilmeyen: "Taslak iptal edilsin": Asıl fiş taslaksa iptal edilir, ters fiş gerekmez. Bugün taslak iptal yolu yok; yeni bir iptal komutu yazılır.) |
| K34 | Sistemin oluşturduğu ters fiş önerisini kim onaylayamasın? | **Finans'ta reddeden ve kaydeden onaylayamasın (Önerilen)** | Ters fişin 'hazırlayanı' Finans'taki reddeden sayılır; o kişi ve işlemi kaydeden muhasebede onaylayamaz. Başka bir muhasebe onaylayıcısı gerekir. (Seçilmeyen: "Yalnız muhasebe yetkisi yeter": Muhasebe onay yetkisi olan herkes onaylayabilir; Finans'taki kişiler ayrıca dışlanmaz.) |
| K35 | Ters fişe genel müdür tutar sınırı (FNS-D136) uygulansın mı? | **Evet, normal ters fiş gibi (Önerilen)** | Mevcut ters fiş kuralları aynen: sınırı aşan ters fiş GM onayı ister. (Seçilmeyen: "Hayır, sınır uygulanmasın": Ret zaten Finans'ta dört gözle onaylandığı için muhasebe ters fişinde GM sınırı aranmaz.) |
| K36 | Ret sonucu oluşan ters kayıtların (kasa/banka ters kaydı ve muhasebe ters fişi) belge numarası hangi seriden versin? | **Mevcut ters fiş serisi (Önerilen)** | Muhasebede mevcut ters fişlerin kullandığı seri aynen kullanılır; kasa/banka ters kaydı asıl hareketin numarasına bağlı görünür. Yeni seri açılmaz. (Seçilmeyen: "Ayrı 'ret' serisi": Retten doğan ters kayıtlar için ayrı bir numara serisi açılır (örn. RET-); seri tanımı ve ayarı gerekir.) Öncülü yanlış; yerine K36-D geçer. |
| K36-D | Düzeltme: Muhasebede ERP tarafında fiş numarası/serisi yok; muhasebe fiş numarası Mikro'dan geri yazılıyor (FNS-D138). Retten doğan ters kayıtların numarası için hangisi? | **ERP numara vermesin, Mikro'nunki gelsin (Önerilen)** | Muhasebe ters fişi asıl fişe bağlı olarak görünür; numarası Mikro aktarımından sonra geri yazılır. Kasa/banka ters kaydı asıl hareketin numarası altında görünür. Yeni seri açılmaz. (Seçilmeyen: "ERP'de muhasebe fişi serisi açılsın": Tüm muhasebe fişleri (asıl ve ters) için ERP tarafında yeni bir numara serisi açılır; seri tanımı, ayar ve Mikro eşleştirmesi gerekir.) Sinan hemen düzeltti: "Erp numara verisn olacaktı"; yerine K36-E geçer. |
| K36-E | K36: ERP fiş numarası versin. Hangi fişlere ERP numarası verilsin ve Mikro numarası ne olsun? | **Serbest metin:** "Bence bunlar erp üretmesi lazım gibi mikroya bağımlı kalmadan gibi" | — (Sunulan seçenekler: "Tüm muhasebe fişleri, Mikro no da saklansın (Önerilen)": Asıl ve ters tüm muhasebe fişleri ERP'de kesinleşince ERP serisinden numara alır. Mikro aktarımından sonra Mikro fiş numarası da (FNS-D138) yanında saklanır; ikisi birlikte görünür. Seri tanımı/ayarı ayrı dilimde kurulur. · "Yalnız retten doğan ters fişler": Sadece ret sonucu oluşan muhasebe ters fişleri ERP numarası alır; diğer muhasebe fişleri bugünkü gibi yalnız Mikro numarasıyla kalır. İki farklı numaralama düzeni oluşur. · "Tüm fişler, Mikro no gösterilmesin": Tüm muhasebe fişleri ERP numarası alır; Mikro numarası ERP ekranlarında gösterilmez. FNS-D138'deki geri yazma değişir.) |

## Kararlar

| No | Konu | Karar | Etkilenen yer |
|---|---|---|---|
| FNS-D235 | Ret gününün dönemi kapalıysa (K32) | FNS-D227/D229 diliminde muhasebe ters fişi ret gününe tarihlenir (FNS-D223). O günün muhasebe dönemi kapalıysa ters fiş önerisi kendiliğinden oluşmaz; "dönem kapalı" uyarısıyla bekler. Muhasebe yetkilisi açık bir dönem ve tarih seçerek öneriyi oluşturur; öneriyi başka kişi onaylar: öneriyi oluşturan muhasebeci de FNS-D237'deki kişilere ek olarak onaylayamaz. Dönem kendiliğinden açılmaz ve sistem tarih seçmez (FNS-D112). | Muhasebe ters fişi, dönem kapanışı |
| FNS-D236 | Asıl muhasebe fişi kesinleşmemişse (K33) | Reddedilen işlemin asıl muhasebe fişi henüz kesinleşmemişse (taslakta ya da hiç hazırlanmamış) karşı olay bekletilir; asıl fiş kesinleştiği anda ters fiş önerisi kendiliğinden oluşur ve onaya düşer. Asıl fiş veya karşı olay silinmez; ret nedeniyle asıl taslak iptal edilmez. | Muhasebe ters fişi, Finans karşı olayı |
| FNS-D237 | Sistemin oluşturduğu ters fiş önerisinin onaylayanı (K34) | Ters fiş önerisinin hazırlayanı Finans'ta işlemi reddeden kişi sayılır. Finans'ta reddeden ve işlemi kaydeden kişi bu öneriyi Muhasebe'de onaylayamaz; onay, muhasebe onay yetkisi olan başka bir kişi tarafından verilir (FNS-D136 hazırlayan ≠ onaylayan ilkesi). | Muhasebe ters fişi, dört göz |
| FNS-D238 | GM tutar sınırı (K35) | FNS-D136'daki şirket bazında ayarlanabilir tutar sınırı bu ters fişlere de aynen uygulanır: sınırı aşan ters fiş Muhasebe Müdürü onayına ek olarak GM onayı ister. Sınırın değeri bu kararla değişmez. Uygulama notu: bugünkü ters fiş onayında GM sınırı adımı yoktur; dilim bu adımı kurar. | Muhasebe ters fişi, onay akışı |
| FNS-D239 | Muhasebe fişi ve ters kayıtların belge numarası (K36-E) | Muhasebe fişlerinin (asıl ve ters, retten doğan ters fiş dahil) numarasını ERP kendisi üretir; ERP numarası Mikro'ya bağımlı değildir, Mikro aktarımını beklemez. Ters fiş asıl fişe bağlı görünür. Kasa/banka ters kaydı asıl hareketin numarası altında görünür (K36 ve K36-D; K36-E değiştirmez). FNS-D138'deki Mikro fiş numarasının geri yazılması bu kararla kaldırılmaz. | Muhasebe fişi numaralama, Mikro aktarımı (FNS-D138), muhasebe ters fişi, kasa/banka ters kaydı |

## Sınırlar

- `NEEDS-SINAN` (açık, karar değil):
  - Eski virmanlarda "kural öncesi" görünümü (EK3/EK4'ten açık).
  - Günlük kasa/banka raporunda (H-3) kendi hesaplar arası virmanın toplamda nasıl gösterileceği (EK6'dan açık).
  - Onay yetkilerinin kimlere verileceği (grant), Muhasebe ters fiş onayı dahil.
  - ERP muhasebe fişi numarasının biçimi (ön ek, yıl/dönem sıfırlaması, şirket bazında seri), hangi anda verileceği (taslak mı
    kesinleşme mi), Mikro'ya aktarılıp aktarılmayacağı ve geri yazılan Mikro numarasının ERP ekranlarında gösterilip
    gösterilmeyeceği (FNS-D239).
  - Asıl muhasebe fişi hiç kesinleşmezse (taslakta kalır veya hiç hazırlanmazsa) bekleyen karşı olayın ne olacağı.
- Bu kararlar mevcut ters fiş mekaniğini (asıl satırların ters yönde tek ters fişle yazılması, bir asıl fiş için en çok bir ters
  fiş) değiştirmez; yeni hesap veya satır kuralı seçmez.
- "Kasa/banka ters kaydının asıl hareketin numarası altında görünmesi" yalnız görünümdür; yeni belge serisi veya numara
  biçimi seçmez.
- Olgu (kod, bu karar anında): ERP'de muhasebe fişi numarası/serisi yoktur; ters fiş asıl fişe bağ (`LinkedJournalId`) ile
  bağlanır. Mikro fiş numarasının aktarımdan sonra geri yazılması FNS-D138 kararıdır; kodda henüz yoktur. FNS-D239 ERP numarası için ayrı bir Muhasebe dilimi
  gerektirir (seri, ayar, migration; K3); bu dosya o dilimin biçimini seçmez. FNS-D227/D229 ters fiş dilimi numarayı bu
  dilimden bağımsız olarak asıl fişe bağla gösterir; ERP numarası dilimi gelince ters fiş de numara alır. Bu dosya numara diliminin canlı öncesi mi sonrası mı
  geleceğini seçmez.
- Sıra: bu dosya EK6'ya (#1448) atıf yapar; trene EK3 → EK4 → EK5 → EK6 → EK7 sırasıyla girer.
- Grant/rol ataması, deployment, environment, secret, Settings etkinleştirme, Critical, production, `OPEN-*` kapatma ve
  `.claude/settings.json` insan kapıları aynen sürer.
