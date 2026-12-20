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
açıklama bulunur. Harcama tarihi
bugün veya öncesi olabilir; "bugün" şirketin İstanbul iş günüdür (Sinan kararı, 20 Aralık 2026, KARARLAR.md eki ~17.47 UTC). Bölüm düzeyindeki masraf merkezi satırda seçilemez; bölüm toplamı hatlardan çıkar.

Beyan önce taslak olarak kaydedilir. Fiş veya fatura, kaydedilmiş taslağın belgeler bölümüne yüklenir ve satıra
bağlanır. Taslak gönderilmeden önce her satırda fiş bulunmalıdır; sistem gönderirken her fişi yeniden denetler.
Aynı fiş (aynı içerik, başka belge olarak yeniden yüklense bile) şirkette yalnız bir beyan satırında kullanılır (#1189 kararı). Geri çekilen beyanın fişi de kilitli kalır: o fiş başka bir beyanda yeniden kullanılamaz.
Gönderilen beyan değiştirilemez; gerekçe yazılarak geri çekilebilir. Taslak da gerekçeyle geri çekilebilir. Beyan
silinmez. Her kayıt yeni sürüm olarak tutulur ve denetim kaydına geçer; aynı işlem tekrar gönderilirse ikinci kayıt
oluşmaz.

Tutarın kaç ondalık basamakla girileceği Ayarlar > Para profilleri ekranındaki "Masraf beyanı tutarı" kaydından gelir.
Bu kayıt girilmeden tutar kabul edilmez; sistem kendisi bir değer seçmez.

`finance.expense-claims.submit-own` iznine sahip kişi yalnız kendi ERP kullanıcısına bağlı çalışan adına beyan girer
ve yalnız kendi beyanlarını görür. `finance.expense-claims.manage` iznine sahip finans sorumlusu, çalışan listesindeki
her aktif çalışan adına beyan girer ve bütün beyanları görür. Bu izinler hiçbir role hazır verilmez.

Gönderilen beyan Onaylarım'da `finance.expense-claims.approve` iznine sahip kişi tarafından onaylanır veya gerekçeyle
reddedilir. Beyanın çalışanının ERP kullanıcısı (taslaktaki ve Organizasyon'daki güncel bağ), beyanı giren ve herhangi bir
turda düzelten, gönderen veya taslağa döndüren kişi ile ikinci adımda ilk onaylayan karar veremez.

- **Birinci adım:** onay iznine sahip, dışlanmamış herkes karar verir; matristeki rol bu adımı kısıtlamaz.
- **İkinci adım:** Ayarlar > Finans politikaları onay matrisindeki "Masraf beyanı onayı" kurallarından gelir; matris
  gönderimin İstanbul iş gününe göre okunur, eşik dahildir. İkinci adımda onayı da reddi de yalnız kuraldaki rol verir.
- **Matris değişirse:** ilk onayda kaydedilen matris (politika ve sürüm) artık geçerli değilse beyan "İlk onaylı" olarak
  bekler; sistem yeni matrisi tahmin etmez. Matris girilmemişse tek onay yeterlidir; okunamazsa karar verilmez.
- **Taslağa döndür:** beyan sahibi veya `finance.expense-claims.manage` yetkisi olan kişi bekleyen beyanı gerekçeyle
  taslağa döndürür; onaylayan döndüremez. Onay baştan başlar; geçmiş ve denetim kaydı
  korunur. Fiş beyana bağlı kalır: yeni bir revizyon fişi çıkarsa bile o fiş başka beyanda kullanılamaz.

Onaylayan, karar vereceği beyanın satırlarını Onaylarım'da salt okunur görür; görünüm yalnız karar bekleyen beyan için ve
karar veremeyecek kişiye kapalı açılır; ikinci adımda yalnız kuraldaki role açılır. Fişleri de salt okunur
açar; bu yoldan belge eklenemez (belge okuma izni rolde yoksa verilmesi insan kararıdır). Onaylanan beyan "Ödemeye hazır" olur;
bu bir ödeme hareketi değildir. Dayanak: #1189 7874130749 ve 7886712243; Sinan kararı, 20 Aralık 2026, KARARLAR.md
ekleri ~14.02, ~14.20, ~15.15 ve ~17.40 UTC (claude/pano-kararlar-20261219).
