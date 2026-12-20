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
her aktif çalışan adına beyan girer ve bütün beyanları görür. Bu izinler hiçbir role hazır verilmez. Onay adımı ve
ödemeye hazır olma ayrı bir sürümde gelir.
