---
kimlik: RK-MUHASEBE-MIZAN-ALT-DEFTER-MUTABAKATI
baslik: Mizan ile alt defter mutabakatı (kontrol hesapları)
durum: yayinda
yetki: accounting.subledger-reconciliation.read
kanit: src/backend/GoymenERP.Api/Endpoints/AccountingEndpoints.SubledgerReconciliation.cs | "/api/v1/accounting/reconciliation"
kanit: src/backend/GoymenERP.Api/Endpoints/AccountingEndpoints.SubledgerReconciliation.cs | "/api/v1/accounting/subledger-control-accounts"
kanit: src/backend/GoymenERP.Api/Endpoints/AccountingEndpoints.SubledgerReconciliation.cs | "/{id:guid}/approval"
kanit: src/backend/GoymenERP.Api/Endpoints/AccountingEndpoints.SubledgerReconciliationExport.cs | "/api/v1/accounting/reconciliation/export"
kanit: src/frontend/goymen-erp-web/src/accounting/capabilities.ts | '/muhasebe/mutabakat'
---
Mutabakat raporu, seçilen tarihe kadar kesinleşmiş fişlerden gelen mizan bakiyesini (borç eksi alacak) alt defterle
karşılaştırır. Yalnız kontrol hesabı olarak eşlenmiş, onaylanmış ve etkin hesaplar rapora girer; eşlenmemiş ya da henüz
onaylanmamış hesap gösterilmez. Alt defter türleri: cari, banka, kasa ve stok.

Cari hesaplar (alıcılar, satıcılar, verilen ve alınan avanslar gibi eşlenmiş bütün cari kontrol hesapları) tek bir "cari"
grubu olarak karşılaştırılır: bu hesapların mizandaki toplamı, cari defterdeki bütün carilerin o tarihe kadarki net
bakiyelerinin toplamıyla karşılaştırılır. Tahsil edilip fişi kesilmiş ama faturaya henüz dağıtılmamış bir tahsilat fark
yaratmaz; fişi kesilmemiş bir tahsilat ise tutarı kadar fark gösterir.
Cari defter, açık kalemi sisteme kabul edildiği güne yazar. Banka ve kasa satırı tek bir banka ya da kasa hesabının o tarihe
kadarki hareket bakiyesini gösterir.

Her satır bir para birimidir; farklı para birimleri toplanmaz ve çevrilmez. Bir hesap belirli bir para birimiyle sınırlı
olsa bile başka para birimindeki bakiyesi kaybolmaz, o para biriminin satırında hesabıyla birlikte görünür. Fark sıfırsa
satır "Eşit", sıfır değilse "Fark" olur; tolerans yoktur. Alt defter okunamıyorsa (yetki yoksa ya da kaynak bağlı değilse)
satır "Okunamadı" olur ve tahmini bir tutar gösterilmez.

Stok satırı, mizandaki stok hesabını stoğun **güncel** değeriyle karşılaştırır (prova-2 kararı; tarihli stok değeri
Ocak'ta gelecek). Seçilen tarih bugünden farklı olsa da satır yine karşılaştırılır, ama değerleme dayanağı "Güncel"
(`valuationBasis = Current`) olarak ve stok değerinin okunduğu an (`subledgerReadAtUtc`) ile gösterilir; diğer satırlar
"Tarihli" (`AsOf`) kalır.

Stok değeri üç parçanın toplamıdır ve parçalar satırda ayrı görünür: **elde** (şirketin kendi deposundaki mal, mevcut
ortalama maliyetle), **dışarıda** (fasoncuda ya da konsinyede duran şirket malı, oraya gönderildiği transferdeki kayıtlı
maliyetle) ve **yolda** (gönderilmiş ama teslim alınmamış transfer, gönderimdeki maliyetle). Yalnız TL karşılaştırılır: TL toplamı karşılaştırmadan önce bir kez kuruşa (muhasebe fiş tutarının ayarlardaki
ondalık sayısına) yuvarlanır ve tolerans yoktur; kuruşun altındaki fark bu yüzden "Fark" sayılmaz, 1 kuruş ve üstü
görünür. Yuvarlanmamış tam değer de satırda gösterilir. USD değerlemesi bilgi olarak görünür, karşılaştırmaya girmez.
Bir parçanın maliyeti bilinmiyorsa (örneğin maliyeti olmayan stok ya da gönderim maliyeti kaydı olmayan transfer) stok
satırı "Okunamadı" olur ve eksik toplam gösterilmez; bilinen parçalar ve sorunun bulunduğu depo ile ürün yine görünür.
Stok değeri okunurken stokta bir hareket kaydedilirse satır o okumada "Okunamadı" görünür; rapor yeniden okunduğunda
güncel değer gelir. Stok tarafını görmek için ayrıca
stok maliyetini görme izni (`inventory.average-cost.read`) gerekir; yoksa satır "Okunamadı" (yetki) görünür.

Raporu okuma yetkisi, eşlenen kontrol hesaplarının mizan tutarlarını da gösterir (mizan okuma yetkisi ayrıca aranmaz).

Kontrol hesabı satırını yetkili kişi hazırlar; satır, başka bir yetkili kişi (örneğin mali müşavir) onaylayınca etkin olur.
Pasife alma ve yeniden etkinleştirme de onayla geçerli olur; onay bekleyen isteği hazırlayan geri çekebilir. Hazırlayan
kendi isteğini onaylayamaz. Hesap, etkin onaylı hesap planında olmalıdır. Bir hesabın tek etkin satırı olur ve bir
defter hesabı tek bir banka ya da kasa hesabına bağlanabilir. Rapor kayıt yazmaz ve hiçbir işlemi durdurmaz.

Ekran: Muhasebe › Mutabakat (`/muhasebe/mutabakat`); tarayıcı kabulüne kadar kapalıdır. Fark raporunda tarih seçilir;
satırda hesaplar, mizan, alt defter, fark, yazıyla durum ve Türkçe neden görünür; ekran hesap yapmaz. Stok kırılımı,
güncel değer uyarısı ve kanıt özeti de vardır. Rapor aynı sunucu cevabından CSV ya da XLSX indirilir. Kontrol hesapları
bölümünde satırlar hazırlanır, istenir ve onaylanır; sonucu belirsiz işlem aynı içerikle yeniden gönderilir.
