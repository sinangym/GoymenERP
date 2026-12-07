# Sinan Kararları — 6 Aralık 2026 EK1 (Critical izinlerin rol bazında dağılımı, Kurulum durumu paneli, açılış avansının riske etkisi ve mahsubu, limit dosyasında 0, #1221 review notlarına açıklamalar)

Bu belge önceki karar dosyalarını silmez; ROL-D48, ROL-D49, SAT-D486, FNS-D155, FNS-D156 ve YOL-D101'i ekler.
Değiştirilen önceki hükümler yalnız şunlardır; her biri ilgili karar satırında, AI karar dizininin tanıdığı fiille
ayrı bir cümleyle yazılıdır:

- **ROL-D39** — "Critical izinler ayrı bölümde kişi bazında seçilir" hükmü, ROL-D44'teki 14 rol–izin hücresi için
  ROL-D48 ile değiştirilir: bu Critical izinler rol paketinin parçasıdır ve rolü taşıyan herkes (rol sahibi ve yedeği)
  alır (S1). ROL-D39'un geri kalanı (sahip + en az bir yedek, GM vekili, riskli birleşim uyarısı, boş kalan iznin
  kimseye verilmemesi, `organization.companies.open`'ın kimseye önerilmemesi, şirket geneli kapsam) sürer.
- **YOL-D83** — "S37'deki 'FIN önerir, FINM onaylar' … bu dosyada karar değildir; kişi seçimi S-1 Critical
  sekmesindedir" cümlesi ROL-D44 ve ROL-D48 ile geçerliliğini yitirir; YOL-D83'ün açılış bakiyesi, döviz, hesap
  tanımı sırası ve tarih hükümleri sürer.

Diğer bütün hükümler geçerlidir; özellikle ROL-D30, ROL-D34, ROL-D43, ROL-D44, ROL-D45, ROL-D46, ROL-D47, KIM-D56,
SAT-D52, FNS-D27, FNS-D30, FNS-D144, YOL-D51, YOL-D76, YOL-D81, YOL-D84 ve YOL-D85 aynen sürer.

**Kaynak:** Sinan, 6 Aralık 2026, Claude oturumu `session_015Usc2pjuUUJToLvVbBKCHL` (açılış hazırlık oturumu,
#1221 review turundan sonra), AskUserQuestion: S1–S2 (21:24 UTC kartı), S3–S5 (21:56 UTC kartı; açılış kodunu yazan
oturumun sorusu), S6 (22:06 UTC kartı). S6 ayrıca Issue #1189 SINAN-CEVAP kaydıdır:
[7465859946](https://github.com/sinangym/GoymenERP/issues/1189#issuecomment-7465859946). S1'in #1189'da ayrı bir
SINAN-CEVAP kaydı yoktur; S1'in dayandığı ROL-D44 dağılımının (S115) kaydı
[7464636117](https://github.com/sinangym/GoymenERP/issues/1189#issuecomment-7464636117)'dir. S3–S5'in soruları
#1189 NEEDS-SINAN 7465683355'te, S6'nın sorusu NEEDS-SINAN 7465830639'da açılmıştı. Soru metinleri ve seçenek
açıklamaları kartlardan aynen aktarılır; köşeli parantez içindeki karar kimlikleri editoryal ektir. Altı cevabın altısı da
önerilen seçenektir; "(Önerilen)" işaretleri soranındır. Depo herkese açık olduğu için kişi adı, müşteri adı, tutar
ve limit değeri yazılmaz.

## Soru ve cevaplar

| # | Soru | Cevap | Seçilen seçeneğin açıklaması (seçilmeyenler) |
|---|---|---|---|
| S1 | Kritik izinlerde bir çelişki çıktı. Önceki kararınız [ROL-D39] kritik izinlerin kişi bazında seçilmesini söylüyor; bugün bunları rol paketlerine koydunuz [S115, ROL-D44]. Sistem aynı roldeki kişilere farklı izin veremediği için, role giren kritik izni o rolü taşıyan herkes alır: rolün sahibi ve yedeği. Doldurduğunuz kişi–rol dosyasında da kritik izinlerin çoğuna zaten rol sahibini ve yedeğini yazmıştınız. Hangisi geçerli olsun? | Rol bazında: sahip ve yedek alır (Önerilen) | "Kritik izin rol paketinin parçası olur; rolü taşıyan herkes, yedekler dahil, alır. Sistem bugün bunu destekliyor ve ek rol gerekmez. Önceki 'kişi bazında seçilir' kararını bu 14 izin için değiştirir. Rolün kime verileceği yine sizin ayrı onayınızdır; hazırlayan kendi kaydını onaylayamaz." Seçilmeyen: "Kişi bazında: ayrı kritik roller" ("Kritik izinler asıl rolden çıkarılır ve küçük ek rollere konur (örneğin 'Finans Müdürü — kritik onaylar'); bu ek rol yalnız seçtiğiniz kişilere verilir. Önceki karar aynen korunur; yedeğe ayrıca vermedikçe yedek kritik onay veremez. Dört ek rol tanımı ve daha fazla atama işi gerekir."). |
| S2 | Şirket kurulum ekranındaki 'Kurulum durumu' paneli bugün yalnız 'ilk yöneticiyi seçme' yetkisi olan kişiye görünüyor; bu yetki hiçbir rolde yok, yani paneli Sistem Yöneticisi de göremiyor. Panel Sistem Yöneticisi'ne görünsün mü? | Evet, yalnız görüntüleme (Önerilen) | "Sistem Yöneticisi ve yedeği kurulumun hangi adımda olduğunu görür; ilk yöneticiyi seçme yetkisi yine hiçbir role girmez. Küçük bir kod değişikliği gerekir; ana oturum yapar." Seçilmeyen: "Hayır, olduğu gibi kalsın" ("Panel yalnız ilk yönetici seçme yetkisiyle görünür. Kurulum durumunu Sistem Yöneticisi ekrandan izleyemez."). |
| S3 | Açılış kodunu yazan oturum soruyor: açılışta bir müşteriden alınmış avans ya da fazla ödeme varsa, bu tutar müşterinin kredi riskini düşürsün mü? Hatırlatma: 27 Ekim kararınıza [SAT-D52] göre canlı kullanımda müşterinin henüz faturaya eşleştirilmemiş ödemeleri açık alacaktan düşülüyor. | Evet, riskten düşsün (Önerilen) | "Açılış avansı, canlıdaki eşleştirilmemiş ödeme gibi sayılır ve aynı para birimindeki açık alacaktan düşülür. Önceki kararınızla aynı kural; avans vermiş müşterinin sevki gereksiz yere onaya düşmez." Seçilmeyen: "Hayır, mahsup edilene kadar düşmesin" ("Avans bir faturayla mahsup edilene kadar riski düşürmez. Daha temkinli; ama avans vermiş müşterilerde daha çok istisna onayı çıkar ve canlıdaki kuraldan farklı davranır."). |
| S4 | Açılış avanslarının sonraki faturayla mahsubu (kapatılması) ne zaman sisteme gelsin? | Canlının ilk haftasında, ayrı iş (Önerilen) | "Açılışta avans açık kalem olarak yüklenir, yaşlandırmada görünür ve riske etkisi çalışır. Faturayla mahsup işlemi canlıdan sonraki ilk hafta eklenir. Açılış dosyası 18 Aralık'a yetişir." Seçilmeyen: "Açılışla birlikte" ("Mahsup işlemi de aynı işte yazılır. İlk günden mahsup yapılabilir; ama açık alacak/borç açılış dosyasının teslimi gecikebilir ve prova-1'i riske atar."). |
| S5 | Müşteriden alınan avans faturayla nasıl mahsup edilsin? Tedarikçiye verilen avans için kararınız belli [FNS-D144]: fatura gelince sistem mahsubu önerir, muhasebe onaylar. Müşteri tarafı için ayrı bir karar yok. | Tedarikçi avansıyla aynı (Önerilen) | "Satış faturası kesilince sistem müşterinin açık avansıyla mahsubu önerir, muhasebe onaylar; kısmi mahsup olur. İki tarafta tek kural olur, kullanıcı için daha kolay." Seçilmeyen: "Tahsilat eşleştirmesi gibi" ("Avansı Finans, tahsilat eşleştirme ekranından faturayla elle eşleştirir; sistem öneri yapmaz. Bugünkü tahsilat akışına benzer, yeni ekran gerekmez."). |
| S6 | Kredi limiti dosyası için bir ayrıntı soruluyor: bir müşterinin sistemde zaten onaylı limiti varken sonradan yüklenen dosyada o müşteriye 0 yazılmışsa ne olsun? (Açılışın ilk yüklemesinde bu durum çıkmaz; dosya ikinci kez yüklenirse çıkar.) | Eski limit kalsın (Önerilen) | "0 satırı uyarıyla atlanır, müşterinin mevcut limiti değişmez. Dosya bir limiti sessizce kaldıramaz; limit kaldırmak ya da düşürmek ekrandan, onayla yapılır. Bugünkü kod böyle davranıyor." Seçilmeyenler: "Limit kaldırılsın" ("Dosyadaki 0, müşterinin limitini kaldırır; sonraki sevkleri istisna onayına düşer. Toplu limit iptali yapılabilir, ama yanlışlıkla 0 yazılan satır limiti siler."); "Dosya reddedilsin" ("Limiti olan müşteriye 0 yazılmışsa önizleme hata verir ve dosya düzeltilmeden gönderilemez. En katı seçenek; dosyayı hazırlayanı düzeltmeye zorlar."). |

## Kararlar

| No | Konu | Karar | Etkilenen yer |
|---|---|---|---|
| ROL-D48 | SYS dışı rollerde Critical izinlerin rol bazında dağılımı (S1; ROL-D44'ü uygular; **ROL-D39'daki kişi bazlı Critical seçimini bu 14 hücre için değiştirir**) | ROL-D44'teki 14 rol–izin hücresi (11 ayrı Critical izin: GM 3, FIN 4, FINM 6, MUHM 1) rol paketinin parçasıdır; rolü taşıyan herkes, yani rolün sahibi ve rolü baştan alan yedeği (ROL-D39), bu izinleri alır. Ayrı "kritik ek rol" açılmaz. Bu karar ROL-D39'daki "Critical izinler ayrı bölümde kişi bazında seçilir" hükmünü bu 14 hücre için günceller. Bu karar YOL-D83'teki "kişi seçimi S-1 Critical sekmesindedir" cümlesini günceller. Hazırlayan kendi kaydını onaylayamaz kuralı (YOL-D51, SAT-D304) aynen uygulanır. Uygulama ayrıntısı (geri alınabilir): GM'de yedek rolü yoktur, vekil vardır ve vekil GM rolünü almaz (ROL-D35, ROL-D39); bu yüzden GM'deki 3 Critical izni yalnız GM rolündeki kişi alır, vekile geçmez. Rol tanımı taslaktır (rol–yetki taslağı v1.4.5, `docs/delivery/ROL_YETKI_TASLAGI_v1.csv`; Critical hücreler `IK` işaretini korur); rolün kişiye atanması ve Critical grant ayrı insan kapısıdır (ROL-D30). SYS ve SYS Yedeği rollerindeki 5 Critical izin ROL-D43'teki gibidir (S121 ile zaten rol bazında). Uygulama ayrıntısı (geri alınabilir): ilk atama paketinin önizlemesinde her Critical izin için onu rol yoluyla alacak kişiler (sahip ve yedek) ayrıca gösterilir. | Rol paketleri (ilk kurulum/rol kataloğu dosyası), ilk atama paketi (ROL-D30), S-1 şablonunun Critical bölümü |
| ROL-D49 | Şirket kurulum ekranındaki "Kurulum durumu" paneli (S2; KIM-D56, ROL-D43'ü uygular) | "Kurulum durumu" paneli Sistem Yöneticisi ve Sistem Yöneticisi Yedeği rolündekilere **yalnız görüntüleme** olarak görünür. İlk yöneticiyi seçme yetkisi (`identity.company-setup.first-admin.assign`) yine hiçbir role girmez (KIM-D56, ROL-D43); panel üzerinden hiçbir ayar, yetki veya kurulum adımı değiştirilemez. Kod değişikliğini ana geliştirme oturumu yapar. Uygulama ayrıntısı (geri alınabilir): panelin görünürlüğünü hangi okuma izninin taşıyacağı (mevcut bir SYS izni ya da yeni bir okuma izni) uygulama PR'ında belirlenir; yeni izin gerekirse kayıt `permission-capability-registration` yoluyla yapılır ve grant yine insan kapısıdır. | Şirket kurulum ekranı (Organization), shell yeteneği, Identity |
| SAT-D486 | Açılış müşteri avansı ve fazla ödemesinin kredi riskine etkisi (S3; SAT-D52, YOL-D81, YOL-D84'ü uygular) | Açılışta yüklenen müşteri avansı ve fazla ödeme açık kalemi, satış kredi riskinde canlıdaki faturaya eşleştirilmemiş ödeme gibi sayılır ve **aynı para birimindeki** açık alacaktan düşülür (SAT-D52 ile aynı kural). Farklı para birimindeki açık alacaktan düşülmez. Uygulama ayrıntısı (geri alınabilir): açılış kodunu yazan oturumun P2-e uygulamasında düşüm aynı para birimindeki açık alacağı en çok sıfıra indirir (gerçek SQL testiyle); avansın aynı para birimindeki açık alacağı aşan kısmının riske etkisi Sinan'a sorulmadı ve bu kararla seçilmez. Bu, EK12'deki "Açık kalemi aşan giden ödemenin riske etkisi (#839 review P3-2, SAT-D52 açık kenarı) sorulmadı." notuyla (`SINAN_KARARLARI_2026-10-28_SATIS_EK12.md`) yakın ama aynı konu değildir. Bu karar limiti tanımsız müşterinin sevk kuralını değiştirmez: limit tanımlanana kadar her kesin sevk tek sevklik istisna ister (YOL-D84 (b), FNS-D30 (1)). | Satış kredi riski (`SalesCustomerRisk`), Finans açık kalem açılışı (P2-e) |
| FNS-D155 | Açılış avanslarının mahsup zamanı (S4; YOL-D81, FNS-D144'ü uygular) | Açılış avansları (müşteriden alınan, tedarikçiye verilen) ve fazla ödemeler açılışta açık kalem olarak yüklenir, yaşlandırmada görünür ve riske etkisi çalışır (SAT-D486). Faturayla mahsup işlemi açılış diliminde yoktur; **canlının ilk haftasında ayrı bir dilim** olarak gelir. O dilim gelene kadar avans açık kalem olarak durur; mahsup için ikinci para hareketi üretilmez. | Finans açık kalem açılışı (P2-e), avans mahsup dilimi (canlı ilk hafta), açılış takvimi (YOL-D87) |
| FNS-D156 | Müşteri avansının mahsubu (S5; FNS-D144'ü müşteri tarafına uygular) | Müşteriden alınan avans tedarikçi avansıyla (FNS-D144) aynı kuralla mahsup edilir: satış faturası kesilince sistem müşterinin açık avansıyla mahsubu önerir, muhasebe onaylar; kısmi mahsup mümkündür. Mahsup edilmeyen avans yaşlandırmada görünür; mahsup yeni para hareketi üretmez (FNS-D144). Uygulama ayrıntısı (geri alınabilir): önerinin hangi avansla eşleştiği (aynı sipariş/proforma bağı, para birimi) ve onaylayan rol, FNS-D155'teki mahsup diliminde FNS-D144 uygulamasıyla aynı biçimde kurulur; hazırlayan onaylayamaz kuralı sürer. | Finans avans ve cari kapama (İP-15, İP-17), avans mahsup dilimi (FNS-D155) |
| YOL-D101 | Kredi limiti dosyasında 0, müşterinin onaylı limiti varken (S6; YOL-D84, YOL-D85, YOL-D76'yı tamamlar) | Açılış kredi limiti dosyasında, sistemde zaten onaylı limiti olan müşteriye 0 yazılmışsa o 0 satırı mevcut onaylı limiti **kaldırmaz ve değiştirmez**; satır uyarıyla atlanır ve eski limit yürürlükte kalır. Limitin kaldırılması ekrandan, onayla yapılır. YOL-D84 (c)'deki "gerçek 0 limit yoktur, 0 satırı uyarıyla atlanır" kuralı onaylı limiti olan müşteri için de aynen geçerlidir. 0 satırı için bugünkü kod (PR #1224, açık) bu davranıştadır. Bu karar yalnız 0 satırını kapsar; dosyadaki pozitif bir değerin mevcut onaylı limitin yerine geçip geçemeyeceği bu kararla belirlenmez (Sınırlar). | Limit yükleme aracı (YOL-D76, PR #1224), limit şablonu |

## #1221 review notlarına açıklamalar

PR #1221'in son iki DOCS review'u (`1cc06c09` üzerinde, review 6213289031 ve 6213298545) bloklamayan P2 notları
bıraktı. Aşağıdaki maddeler Sinan kararı değildir; karar metnini kodla ve diğer kararlarla eşleyen açıklamalardır.
Her biri **Uygulama ayrıntısı (geri alınabilir)**'dır; yeni politika seçmez.

- **ROL-D43 — iki rolün yüklenmesi.** ROL-D43, ilk kurulum dosyasının iki sistem rolü (Sistem Yöneticisi 39 izin,
  Sistem Yöneticisi Yedeği 39 izin) tanımladığını söyler. #1221 merge edildiğinde `main`'deki kurulum komutu dosyada
  tek rol taşıyordu (`SetupCommandLine`, `IdentityInitialReferenceV1`; rol kodu `Identity:AdminRoleCode` ile aynı
  olmak zorunda). Yedek rolünün ve diğer onaylı rollerin aynı dosyayla yüklenmesini ana oturumun açık PR #1225'i
  ("kurulum dosyasında onaylı rol kataloğu", K3) ele alır. #1225 merge edilene kadar Sistem Yöneticisi Yedeği rolü
  bu komutla yüklenemez; sistem bu durumda yüklemeyi reddettiği için güvenli tarafta kalır. İki rolün sahip–yedek
  yükü: rol kurgulama (`identity.roles.manage`) yalnız Sistem Yöneticisi rolünde, erişim onayı
  (`identity.access.approve`) yalnız Yedek rolündedir; bir kişi her iki rolü birden almamalıdır, aksi halde ROL-D34
  ayrımı kalkar. Atama ayrı insan kapısıdır (ROL-D30).
- **ROL-D46 — kapsam.** S118 sorusu "açma, düzenleme ve aktifleştirme" diyordu. ROL-D46'daki "pasifleştirme" ve
  "SMM sınıfı" işlemleri S118'de ayrıca sayılmamıştır; bugünkü kodun aynı `ProductMasterAssignment` atamasına
  bağladığı işlemlerden çıkarılmıştır ve bu dosyada uygulama ayrıntısı olarak işaretlenir. SMM sınıfı atamasının
  başka atamadan türetilmediği (SAT-D422) not edilir; kurulum dosyası Sinan onayına sunulurken SMM sınıfı ataması
  ayrıca gösterilir. ROL-D46 rol paketi içeriği değildir; kişi düzeyinde açık atama kararıdır ve atamanın
  hazırlanması grant kapısıdır (ROL-D30). ROL-D46'daki "açık uygulama noktası" (SYS yedeğinin ayrı rolde bu işlemleri
  yapabilmesi) PR #1225'te `ProductMasterAssignment` kabul edilen rol kodlarına `SYSTEM_ADMINISTRATOR_BACKUP`
  eklenerek ele alınıyor; #1225 merge edilene kadar not sürer.
- **ROL-D44 ↔ ROL-D39 / YOL-D83.** Review, ROL-D44'ün ROL-D39'daki kişi bazlı Critical seçimiyle ve YOL-D83'teki
  "bu dosyada karar değildir; kişi seçimi S-1 Critical sekmesindedir" cümlesiyle ilişkisinin yazılmadığını buldu. Bu
  ilişki Sinan'a S1'de soruldu ve ROL-D48 ile karara bağlandı (rol bazında; sahip ve yedek alır). Böylece ROL-D44
  (dağılım), ROL-D48 (rol bazında alım) ve YOL-D83 (açılış bakiyesi hükümleri) birlikte okunur; YOL-D83'teki eski
  cümle yukarıda belirtildiği gibi geçerliliğini yitirir.

## Sınırlar

- Kişi adları, kişi–rol eşlemesi, müşteri adları, avans tutarları ve limit değerleri bu dosyada ve depoda yer almaz.
- ROL-D48 hiçbir role, kişiye veya kullanıcıya izin vermez ve rol–yetki taslağındaki `IK` işaretlerini değiştirmez;
  rol paketi taslaktır. Kişiye rol atama ve Critical grant ilk atama paketinde Sinan'ın açık paket onayıyla
  uygulanır (ROL-D30).
- ROL-D49 yeni bir rol veya grant açmaz; ilk yönetici seçme yetkisi hiçbir role girmez (KIM-D56).
- SAT-D486, avansın aynı para birimindeki açık alacağı aşan kısmının riske etkisini seçmez; gerekirse
  `NEEDS-SINAN` ile ayrıca sorulur.
- **YOL-D101 açık noktası — Açık: NEEDS-SINAN (sorulacak).** Açılış kredi limiti dosyasındaki **daha düşük pozitif**
  bir değerin (genel olarak pozitif bir değerin) mevcut onaylı limitin yerine geçip geçemeyeceği Sinan tarafından
  karara bağlanmadı. Bugün açık PR #1224 bunu ASSUMPTION olarak uygular: önizlemede `LimitReplaced` uyarısı çıkar ve
  ikinci kişinin onayıyla yeni değer eski limitin yerine geçer. Bu dosya bir politika seçmez; S6 seçeneğindeki
  "limit kaldırmak ya da düşürmek ekrandan, onayla yapılır" cümlesi 0 satırı bağlamında okunur.
- FNS-D155/FNS-D156 mahsup dilimini yazmaz; dilim canlının ilk haftasında ayrı PR olarak gelir (para/stok etkisi
  olduğu için K3 kapısıyla).
- ROL-D46'daki SMM sınıfı ataması kurulum dosyası onayında Sinan'a ayrıca gösterilmeden uygulanmaz; gerekirse
  `NEEDS-SINAN` ile sorulur.
- Bu dosya kod, test, seed, sözleşme, rol–yetki taslağı veya `KARAR_SICILI` değiştirmez; hiçbir `OPEN-*` kapatılmaz.
- İnsan kapıları değişmez: deployment, environment, secret, Settings etkinleştirme, grant/rol/Critical, production
  aktivasyonu, `OPEN-*` kapatma ve `.claude/settings.json`.
