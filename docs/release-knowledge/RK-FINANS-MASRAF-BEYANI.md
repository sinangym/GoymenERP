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
Gönderilen beyan değiştirilemez; gerekçe yazılarak geri çekilebilir. Taslak da gerekçeyle geri çekilebilir. Beyan
silinmez. Her kayıt yeni sürüm olarak tutulur ve denetim kaydına geçer; aynı işlem tekrar gönderilirse ikinci kayıt
oluşmaz.

Tutarın kaç ondalık basamakla girileceği Ayarlar > Para profilleri ekranındaki "Masraf beyanı tutarı" kaydından gelir.
Bu kayıt girilmeden tutar kabul edilmez; sistem kendisi bir değer seçmez.

`finance.expense-claims.submit-own` iznine sahip kişi yalnız kendi ERP kullanıcısına bağlı çalışan adına beyan girer
ve yalnız kendi beyanlarını görür. `finance.expense-claims.manage` iznine sahip finans sorumlusu, çalışan listesindeki
her aktif çalışan adına beyan girer ve bütün beyanları görür. Bu izinler hiçbir role hazır verilmez.

Gönderilen beyan Onaylarım'da `finance.expense-claims.approve` iznine sahip bir kişi tarafından onaylanır veya
gerekçeyle reddedilir. Beyanın çalışanının ERP kullanıcısı, beyanı giren, taslağı düzelten, gönderen ve ikinci adımda
ilk onaylayan onaylayamaz. İkinci onay gerekip gerekmediği Ayarlar > Finans politikaları onay matrisindeki "Masraf beyanı
onayı" kurallarından gelir: beyan toplamı bir adım kuralının eşiğine ulaşırsa (eşik dahil) o adım kuralın rolüyle
onaylanır. Matris girilmemişse tek onay yeterlidir; matris okunamazsa onay verilmez. Onaylanan beyan "Ödemeye hazır"
olur. İlk onaydan sonra ikinci onay beklenirken beyan geri çekilebilir; ödemeye hazır beyan geri çekilmez.
