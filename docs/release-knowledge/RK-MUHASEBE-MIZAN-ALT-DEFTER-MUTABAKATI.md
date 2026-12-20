---
kimlik: RK-MUHASEBE-MIZAN-ALT-DEFTER-MUTABAKATI
baslik: Mizan ile alt defter mutabakatı (kontrol hesapları)
durum: yayinda
yetki: accounting.subledger-reconciliation.read
kanit: src/backend/GoymenERP.Api/Endpoints/AccountingEndpoints.SubledgerReconciliation.cs | "/api/v1/accounting/reconciliation"
kanit: src/backend/GoymenERP.Api/Endpoints/AccountingEndpoints.SubledgerReconciliation.cs | "/api/v1/accounting/subledger-control-accounts"
kanit: src/backend/GoymenERP.Api/Endpoints/AccountingEndpoints.SubledgerReconciliation.cs | "/{id:guid}/approval"
---
Mutabakat raporu, seçilen tarihe kadar kesinleşmiş fişlerden gelen mizan bakiyesini (borç eksi alacak) alt defterle
karşılaştırır. Yalnız kontrol hesabı olarak eşlenmiş, onaylanmış ve etkin hesaplar rapora girer; eşlenmemiş ya da henüz
onaylanmamış hesap gösterilmez. Alt defter türleri: cari, banka, kasa ve stok.

Cari hesaplar (alıcılar, satıcılar, verilen ve alınan avanslar gibi eşlenmiş bütün cari kontrol hesapları) tek bir "cari"
grubu olarak karşılaştırılır: bu hesapların mizandaki toplamı, cari defterdeki bütün carilerin o tarihe kadarki net
bakiyelerinin toplamıyla karşılaştırılır. Tahsil edilip fişi kesilmiş ama faturaya henüz dağıtılmamış bir tahsilat fark
yaratmaz; fişi kesilmemiş bir tahsilat ise tutarı kadar fark gösterir. Fark çıkarsa hangi hesapta olduğu ayrıca incelenir.
Cari defter, açık kalemi sisteme kabul edildiği güne yazar. Banka ve kasa satırı tek bir banka ya da kasa hesabının o tarihe
kadarki hareket bakiyesini gösterir.

Her satır bir para birimidir; farklı para birimleri toplanmaz ve çevrilmez. Bir hesap belirli bir para birimiyle sınırlı
olsa bile başka para birimindeki bakiyesi kaybolmaz, o para biriminin satırında hesabıyla birlikte görünür. Fark sıfırsa
satır "Eşit", sıfır değilse "Fark" olur; tolerans yoktur. Alt defter okunamıyorsa (yetki yoksa ya da kaynak bağlı değilse)
satır "Okunamadı" olur ve tahmini bir tutar gösterilmez. Stok değeri için bu sürümde okuma yoktur; stok satırı her zaman
"Okunamadı" görünür (prova-2 güncel değerle, tarihli değer Ocak'ta).

Raporu okuma yetkisi, eşlenen kontrol hesaplarının mizan tutarlarını da gösterir (mizan okuma yetkisi ayrıca aranmaz).

Kontrol hesabı satırını yetkili kişi hazırlar; satır, başka bir yetkili kişi (örneğin mali müşavir) onaylayınca etkin olur.
Pasife alma ve yeniden etkinleştirme de onayla geçerli olur; onay bekleyen isteği hazırlayan geri çekebilir. Hazırlayan
kendi isteğini onaylayamaz. Hesap, etkin onaylı hesap planında olmalıdır. Bir hesabın tek etkin satırı olur ve bir
defter hesabı tek bir banka ya da kasa hesabına bağlanabilir. Rapor kayıt yazmaz. Fark çıkan rapor, şirket
otomatik durdurmayı açtıysa yalnız fark çıkan grubun kayıt girişini durdurur (ayar kapalı başlar; RK-AYARLAR-ERP-CALISMA-DURDURMA). Ekran
sonraki sürümde gelecektir.
