---
kimlik: RK-FINANS-MASRAF-BEYANI
baslik: Masraf beyanı: taslak, satırlar, fiş, gönderme ve geri çekme
durum: yayinda
yetki: -
kanit: src/backend/GoymenERP.Api/Endpoints/FinanceEndpoints.ExpenseClaims.cs | "/api/v1/finance/expense-claims"
kanit: src/backend/Modules/Finance/GoymenERP.Modules.Finance.Contracts/ExpenseClaimV1.cs | finance.expense-claims.submit-own
kanit: src/frontend/goymen-erp-web/src/finance/expenseClaimText.ts | Masraf beyanlarım
---
Finans > Masraf beyanlarım ekranında çalışan, işletme adına yaptığı harcamayı beyan eder. Beyan bir çalışana bağlıdır ve
bir para biriminde girilir. Her satırda masraf kalemi, hat/tesis düzeyindeki masraf merkezi, harcama tarihi, tutar ve
açıklama bulunur. Bölüm düzeyindeki masraf merkezi satırda seçilemez; bölüm toplamı hatlardan çıkar.

Beyan önce taslak olarak kaydedilir. Fiş veya fatura, kaydedilmiş taslağın belgeler bölümüne yüklenir ve satıra
bağlanır. Taslak gönderilmeden önce her satırda fiş bulunmalıdır; sistem gönderirken her fişi yeniden denetler.
Aynı fiş (aynı içerik, başka belge olarak yeniden yüklense bile) şirkette yalnız bir beyan satırında kullanılır (Sinan,
#1189). Geri çekilen beyanın fişi de kilitli kalır: o fiş başka bir beyanda yeniden kullanılamaz.
Gönderilen beyan değiştirilemez; gerekçe yazılarak geri çekilebilir. Taslak da gerekçeyle geri çekilebilir. Beyan
silinmez. Her kayıt yeni sürüm olarak tutulur ve denetim kaydına geçer; aynı işlem tekrar gönderilirse ikinci kayıt
oluşmaz.

Tutarın kaç ondalık basamakla girileceği Ayarlar > Para profilleri ekranındaki "Masraf beyanı tutarı" kaydından gelir.
Bu kayıt girilmeden tutar kabul edilmez; sistem kendisi bir değer seçmez.

`finance.expense-claims.submit-own` iznine sahip kişi yalnız kendi ERP kullanıcısına bağlı çalışan adına beyan girer
ve yalnız kendi beyanlarını görür. `finance.expense-claims.manage` iznine sahip finans sorumlusu, çalışan listesindeki
her aktif çalışan adına beyan girer ve bütün beyanları görür. Bu izinler hiçbir role hazır verilmez.

Gönderilen beyan Onaylarım'da `finance.expense-claims.approve` iznine sahip bir kişi tarafından onaylanır veya
gerekçeyle reddedilir. Beyanın çalışanının ERP kullanıcısı (taslakta kayıtlı olan da, Organizasyon'da şu an bağlı olan
da; çalışan sonradan bir kullanıcıya bağlanırsa o kullanıcı da karar veremez), beyanı giren, taslağı düzelten, gönderen ve
ikinci adımda ilk onaylayan karar veremez. Çalışan bilgisi okunamazsa karar verilmez ve Onaylarım listesi açılmaz.

- **Birinci adım:** onay iznine sahip, dışlanmamış herkes onaylar veya reddeder; matristeki rol bu adımı kısıtlamaz
  (Sinan, #1189 7874130749 ve 20 Aralık kararı).
- **İkinci adım:** gerekip gerekmediği Ayarlar > Finans politikaları onay matrisindeki "Masraf beyanı onayı"
  kurallarından gelir. Matris, beyanın gönderildiği iş gününe (İstanbul saati) göre okunur. Beyan toplamı ikinci adım
  kuralının eşiğine ulaşırsa (eşik dahil, ölçekten bağımsız) beyan ilk onaydan sonra "İlk onaylı" olur. İkinci adımda
  onayı da reddi de yalnız kuraldaki rol verir (Sinan, 20 Aralık kararı).
- **Matris değişirse:** ikinci adım yalnız ilk onayda kaydedilen matris (aynı politika ve sürüm) hâlâ geçerliyse ve hâlâ
  ikinci adım istiyorsa tamamlanır. Matris sona erdiyse, yeni sürüm ya da başka politika geldiyse veya eşik değiştiyse
  beyan "İlk onaylı" olarak bekler; ne onay ne ret kaydedilir. Bu durumda hangi matrisin uygulanacağı karara bağlı
  değildir; sistem tahmin etmez. Beyan sahibi veya yönetici (geri çekmeyle aynı kapsam) bekleyen beyanı gerekçeyle
  **taslağa döndürür** (Sinan, 20 Aralık kararı): gönderme ve ilk onay bilgisi (onaylayan, kaydedilen matris) temizlenir,
  beyan düzeltilip yeniden gönderilir ve onay o günün matrisiyle baştan başlar. Geçmiş, komut kayıtları ve audit korunur;
  fişler aynı beyanda kalır ve başka beyanda kullanılamaz. Geri çekme kapanış adımı olarak kalır.
- Matris girilmemişse (beyanın para biriminde kural yoksa da Ayarlar "yapılandırılmamış" cevabı verir) tek onay yeterlidir;
  matris okunamazsa onay verilmez, ikinci adımda ret de verilmez.

Onaylanan beyan "Ödemeye hazır" olur; bu bir ödeme hareketi değildir. İlk onaydan sonra ikinci onay beklenirken beyan geri
çekilebilir; ödemeye hazır beyan geri çekilmez. Onaylarım, Work sözleşmesi gereği sahibin ret kodunu göstermez; masraf
beyanı kararı reddedilirse ekran olası nedenleri tek cümlede sayar.
