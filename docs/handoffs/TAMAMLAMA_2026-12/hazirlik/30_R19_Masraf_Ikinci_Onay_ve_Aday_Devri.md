# R19 — Masraf ikinci onay riski, aday devri ve kanıt eşlemesi

Temel doküman ucu: `3fd2fe54b0beab2680d32a2c882084b3deea516d`. R19 yeni işletme kararı içermez;
aşağıdaki kontroller **teknik öneridir**, Sinan'ın sözü olarak okunmaz. On üçüncü karar seti
(R18) ve tarihçesi `KARARLAR.md`'de değişmeden durur; yeni karar seti açılmadı.

Sınıflar: **[K]** kullanıcı kararı · **[Ö]** teknik öneri · **[B]** sahibin beyanı ·
**[İ]** orkestratörün kaynak/GitHub okuması · **[Ç]** çalışma sonucu · **[KA]** bağımsız kabul.

## §0 Zaman ve uzak durum (20 Ara 13.11–13.12 UTC okuması) [İ]

| Ref | Değer |
|---|---|
| main | e0917ca4db55dbd1796c0c48115b00602cb51dc6 |
| claude/tren-13 | 7040b66cf6d22e2faa124efeea4e60d0d8696d9d |
| claude/tren-13-k3-1445-aday | uzakta yok (beklenen yayım 21.01 UTC) |
| claude/ip17-k1c-eksik-fis-ekrani | uzakta yok |
| claude/fns-manual-bank-submit (#1501) | 8790547a4dd89d6ecf208ea907df6a63940c4aa5, taslak |
| #1477 | a0bd4214, taslak, taban claude/tren-13 |
| #1499 | 6e0e1487, taslak, taban claude/ip17-k1-mikro-aktarim |
| #1497 | 72e9a355, taslak, taban claude/ip08-m1c-kararlar |
| #1502 | 3aeee44a, taslak |
| #1500 | **a6256a6fcbf0b33c353dffc31df8d59b5ab863bb** (13.08.19Z; 407b326d'den +1 commit) |
| #1503 | 51ac1941, taslak |
| Açık PR | 58 |

Aday başı/ağacı oluşmadı; inceleme 0/2; aday PR'ı ve ilk koşular yok. 21.01 ve 21.05 henüz
gelmedi; bu kayıtta o saatlere ait hiçbir şey gerçekleşmiş sayılmaz.

## §1 Masraf — ikinci onayda kuralın kaybolması (#1503 51ac1941 → #1500) [Ö]/[İ]

R19'un kaynak okumasına dayanan **koşullu** risk: ilk karar FirstApproved ve matris kimlik/sürümünü
kaydettikten sonra matris aynı gün sonlandırılırsa, özel rolü taşımayan genel onay yetkilisi beyanı
Approved yapabilir. Gerçek kullanıcı işlemi veya para çıkışı gözlenmedi. Kaynak zinciri ve kabul
ölçütü R19 §1'deki gibi masraf sahibine iletildi (13.12 UTC, teslim edildi). Aynı gün yeni matris /
eşik / rol / tekrar / yetki kaybı / kesinti örnekleri ve İstanbul–UTC gün sınırı (1 Ocak 2027 00.15
TR = 31 Aralık 21.15 UTC) ayrı istendi. Önceki mi yeni mi matrisin uygulanacağına dair açık karar
yoksa yeni kural uydurulmaz; gerekirse kalan seçim bildirilir.

12.29.36 UTC kartı [K, R18 karar 4 ile doğrulandı]: "Yalnız kuraldaki rol" yalnız ikinci masraf
onayı içindir. Yeniden sorulmadı.

## §2 Masraf alt dalı ve durdurma

### #1500 a6256a6f [İ]
- Commit mesajı: "review fixes: no vault DI cycle, authority class fence, receipt once". Sahibinin
  kanıtı henüz gelmedi [B yok]. DI döngüsünün gerçek uygulama kayıtlarıyla kurulduğu ve fiş okuması
  istendi; sahte belge okuyucusuyla geçen test bunu ölçmez.
- Değişen dosyalar arasında `FinanceBankAccount…`/`FinanceDraft…SqlServerRelationalAcceptanceTests.cs`,
  `PlatformTenantQueryFilterBypassGuardTests.cs`, `tools/relational_inventory/finance.txt` var. Bunlar
  kalıcı adayın dokuz dosyası arasındadır; sabitleri adaya taşınmaz, birleşimde yeniden üretilir.
  Sahibe ve trene bildirildi.
- Koşular: CI 50629229813 **failure** (ilk hata satırı henüz okunmadı); UI catalog 50629229820
  success; C-01 50629229822 ve Cari C006 50629229802 okuma anında in_progress. Yeni koşu başlatılmadı.
- İnceleme: değişiklik isteyen iki görüş fff772dc'de (6429839178, 6429839711). a6256a6f ve
  #1503 51ac1941'de tam inceleme 0/2.
- 11.15.18 UTC kartı [K, doğrulandı] kapsamındaki aynı fiş örnekleri (iki satır, iki beyan, farklı
  belge kimliği aynı içerik, eşzamanlı istek, başka şirket, yanlış sahip/sürüm, değişen içerik,
  yazımdan önce kaybedilen yetki) sahibinden ayrı istendi.

### Önceki CI okuması [İ, R18 §6'dan aktarılmadı, yalnız atıf]
#1500 50624623215 ve #1503 50625199740: SQL keşfinde 3.148/3.150 ad (fazla = beş RecordFirst);
recovery/release 2.169/2.174. Bunlar 407b326d/51ac1941 uçlarına aittir; a6256a6f'ye taşınmaz.
Keşfin durması asıl masraf testlerinin geçtiği anlamına gelmez.

### #1502 3aeee44a [İ]
Değişmedi. Tek kök (guard'ın uç adına bağlı olup Work dağıtıcısını görmemesi) izlenmeye devam;
beş V2 hareketi, ortak onay yolu, banka/kasa gerçek ödeme türü ve geçmiş tarihli raporun bugünkü
işlemi durdurmaması ayrı kontrol olarak açık. Otomatik durdurma etkinleştirilmez.

## §3 Tren-13 aday devri — kanıtın ait olduğu ağaç [İ]/[B]

| Uç | Ağaç | Ölçüm | Sınıf |
|---|---|---|---|
| Tren A+E 3b057dd98fdb089e7dd7bd6ecf1122dd4ef34de7 | — | recovery 51/51, release 16/16, risky 2.145, migration 461, DbContext 21, depo 78, keşif 3.131 | [B]/[Ç] yerel |
| #1441 B+C d730abb3aa95e40625675afe24b1b036668c0a42 | 6f8233d0fe5f61792e4e0d96ecd51e7a4659068b | mimari 421/424 (çıkış 1; üçü AI payı), izole sentetik SQL 110/0/0 çıkış 0, iki 88'lik liste eşleşti | [B]/[Ç] yerel |
| #1441 son uç da09be6aae65f2bdd7d6334faa3446795548a97b | d09388db0aad2a498daeb7d8a859e2d1d5a2b602 | finance.txt beklenen özeti değişti; 110 ve 421/424 **bu uca aktarılmaz** | [B] |

Trene 13.12 UTC'de iki ağaç ayrımı ve 21.01 sırası bildirildi (teslim edildi). 12.56/12.57 aktarımları
aynı koşudur; tam filtre komutu ilk kaynaktan alınacak (henüz alınmadı).

Açılış öncesi/sonrası ölçütler R19 §3'teki gibidir: son ağaçta 87→88 tek ek
ExpensePaymentRejections; 577→582; beş RecordFirst birer kez; 3.131; finance.txt
`258c22c980294c07c931db21264031f62d148727f2c36d342a002956bc20cc28`; 110 SQL vakası son ağaçta yeniden.
587/98, 588/91, 593/101 yalnız R18 küme tahminidir.

21.05 [Ö]: kuyruk değerlendirmesi ile adayın yayımı ayrı; bu saat birleştirme emri değildir. Aday
ölçülürken aynı hedef dalı değiştiren işlemler sıraya alınır. R10 tekil işlem yetkisi ve şartları
aynen sürer.

## §4 Mikro ve mutabakat [İ]

- #1499 6e0e1487: iki tam K3 görüşü 6430232413, 6430245302 (COMMENTED; APPROVED gösterilmez).
  A'nın B'nin incelemesini okumadığı beyanı [B]; bağımsızlık kanıtı ve R10 işlem kararı ayrı.
  A 130/130, B 129/129 farklı filtre [B]. CI 50624788647 iptal, UI catalog success. Bunlar K1c veya
  trenin kabulü değildir.
- #1477 a0bd4214 taslak: tam görüşler önceki 22bc15e1'de (6426305983, 6426272594); son uçta
  yalnız DELTA-OK (6426490976, 6426566137). Aradaki commit test kayıtları ve katalogları değiştiriyor;
  K3 son uç şartı "mekanik" ifadesiyle kapatılmaz. #1499 incelemeleri #1477'nin eksiğini karşılamaz.
  #1477 önce değerlendirilir; 21.05'te ikisine de peşin onay yok.
- Karar 4 kayıt kontrolü: doğrulanmış dört kart, #1189/7884027915'in bütün maddelerini kapsamaz.
  #1499'daki önceki fişlerin sahibi, ters fişin asıl fişten önce beklemesi ve kaynak carisinin seçimi
  için doğrudan karar/özgün kart dayanağı **henüz bulunmadı — açık**. Yalnız ortak hesap yorumu yetmez.
- K1c: uzakta yok. Diğer şirkette aynı yıl/numara, üç fişli kabul ve AccountingMikroExportStoreV1.cs
  589–657 kodsuz Hazır karşı örneği istenecek kanıtlar arasında.
- Muhasebe şeması: iki zincir (#1477→#1499; #1476→#1493→#1498→#1497) ve #1502/#1476. Snapshot
  blobları #1497 7cc6f3f4, #1499 fe8bce8f; birleşimde tek sorumlu bütün modelden üretir. Migration
  sırası 20261219173625 → 20261219174745 → 20261220094535. Yeniden numaralandırma veya ortak DB izni yok.
- #1497 72e9a355: gerçek hedef #1498; "açık kalem" düzeltmesi geldi; inceleme 0/2, CI 50626291210
  iptal, UI catalog success. Önceki uçtaki 2.153 yeni başa taşınmaz.

## §5 A, Finans, G

- **A ac84098f** [B]: filtre 196/196 ve tam Satış 3.358/3.358 ayrı ölçümler. İki tam K3 incelemesi
  açık. R18_ContractAllocationRevisionFacts.sql (6 kabul, 11 ret, 547 beklenir) **çalıştırılmadı**;
  yetkili bir oturumun izole sentetik ortamı varsa sqlcmd -b ile ölçülebilir [Ö]; imkân yoksa açık.
  Betik geçse de gerçek migration kurulum kanıtı değildir. S5 testi yazılmadı. Migration geçmişi
  hiçbir veritabanında sorgulanmadı.
- **Finans** [B]: yerel 442ece2d4 (yalnız önek); tam SHA/ağaç/ebeveyn/dokuz dosya farkı sahibinden
  alınacak. 3.399/3.399; SQL ilk 104/114 ("SQL Server not accessible"), tekrar 114/114 çıkış 0 — ilk
  ölçüm silinmez; ön yüz 5.340/5.340. Yarış testi ve E2E yok. Bu dosyalar tren adayına eklenmez.
  Ayrı inceleme dalı için kullanıcıya sorulan soru **yanıt bekliyor**; ikinci kez sorulmadı.
  #1501 8790547a'daki iki görüş yeni içeriği kapsamaz.
- **G / AG-177**: 22 Aralık başlangıcı, iki dosya ve doğrudan test sınırı aynen. Değişiklik yok.

## §6 Değişmeyenler

78 zorunlu işin 70'i kesim öncesi, 8'i sonrası; 21 Ara C/D/E, 22 Ara G/H, 23 Ara Prova-2, 24 Ara
AG-182. AG-007, AG-176 açık. #1469 bitmeden PartyLedgerService.cs için ikinci yazar yok. O-5 R16
başlatılmadı. 13 oturum sınırı sürer. Bu kayıtla yeni oturum, hatırlatma, GitHub yorumu, PR, koşu,
push veya merge yapılmadı.

## §7 Bildirimler (13.12 UTC) [İ]

| Alıcı | İçerik | Durum |
|---|---|---|
| Masraf sahibi | §1 ikinci onay riski + §2 DI/fiş/CI ve aday dosyaları çakışması | teslim edildi; yanıt yok |
| Tren | §3 iki ağaç ayrımı, 21.01 sırası, #1500 çakışması | teslim edildi; yanıt yok |

## §8 Ek — 20 Ara 13.14 UTC

- **Tren** [B]: R19 notu alındı. 110/110 ve 421/424 yalnız d730abb3 (ağaç 6f8233d0) kaydı;
  da09be6a'ya veya birleşik adaya aktarılmıyor. #1500 a6256a6f adaya girmez. 21.01'de şartlar
  tutarsa yalnız 3b057dd9 push edilecek; PR yok. Henüz gerçekleşmedi.
- **#1497 72e9a355** [İ]: iki tam K3 görüşü 6430335462 (13.08.24Z) ve 6430349351 (13.11.47Z),
  ikisi de bu tam uçta, GitHub durumu COMMENTED (APPROVED değil). Sahibin beyanı [B]: 13→14 argüman,
  lateAcceptance decoder ve "açık kalem" metni kapandı; CSV/XLSX kanıtı ayrı okuyucuyla. §4'teki
  "inceleme 0/2" bu uç için 2/2 tam görüş olarak güncellenir; bağımsızlık kanıtı ayrı değerlendirilir.
  CI 50626291210 iptal durumu değişmedi; zincir #1476 → #1493 → #1498 → #1497. Tren girişi R10
  21.05 değerlendirmesine kalır; peşin onay yok.

## §9 Ek — 20 Ara 13.27 UTC · #1502

- [İ] Yeni uç e75510a233f995768536525d95bd181888cbbc74 (3aeee44a'dan +1 commit, 18 dosya), taslak.
  Koşular: CI 50630853374, C-01 50630853350, Cari C006 50630853366 **cancelled**; UI catalog
  50630853364 success. İnceleme bu uçta 0/2 (sahibe göre iki yeni tam K3 başladı).
- [B] Sahip: Onaylarım kind→grup tablosu, V2 stok uçları, ters yön testi, kasa ödemesi, 403'ün 423'ten
  önce gelmesi; stok durmuşken iki yolda 0 hareket, yeniden başlatınca 1, diğer grup açık, geçmiş
  tarihli rapor 0 yazma; hedefli 28/28 (yerel). Önceden var olan ayrı bulgu: Onaylarım yolunda stok
  sayım kararı durdurma yokken 503 dönüyor — doğrulanmadı.
- [Ö] "Otomatik durdurma yalnız bugünün tarihi ve manage izniyle" ifadesi için R19 sınırı (otomatik
  durdurma etkinleştirilmez) sahibe hatırlatıldı; kodda nasıl durduğu soruldu. Yanıt yok.
- 13.28 UTC [İ]: e75510a2'de `SettingsCompanyPolicyAdministration.Transition.cs:113`
  `if (setting?.BooleanValue != true) return stopped;` — `transition.auto-stop-on-difference` kaydı
  yoksa otomatik durdurma çalışmaz; migration 20261220094236 yalnız CHECK listesini genişletiyor,
  varsayılan satır eklemiyor. Varsayılan KAPALI; R19 sınırı karşılanıyor. Açma yetkisi
  7871442056 kararına dayanan `settings.transition-stop.manage` izninde. Sahibin önerdiği kilit/ret
  değişikliği yapılmadı (yeni politika olurdu); push yok, ayar hiçbir ortamda açılmadı.
