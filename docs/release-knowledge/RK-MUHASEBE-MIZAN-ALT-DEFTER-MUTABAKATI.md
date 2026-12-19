---
kimlik: RK-MUHASEBE-MIZAN-ALT-DEFTER-MUTABAKATI
baslik: Mizan ile alt defter mutabakatı (kontrol hesapları)
durum: yayinda
yetki: accounting.subledger-reconciliation.read
kanit: src/backend/GoymenERP.Api/Endpoints/AccountingEndpoints.SubledgerReconciliation.cs | "/api/v1/accounting/reconciliation"
kanit: src/backend/GoymenERP.Api/Endpoints/AccountingEndpoints.SubledgerReconciliation.cs | "/api/v1/accounting/subledger-control-accounts"
---
Mutabakat raporu, seçilen tarihe kadar kesinleşmiş fişlerden gelen mizan bakiyesini (borç eksi alacak) alt defterle
karşılaştırır. Yalnız kontrol hesabı olarak eşlenmiş ve etkin hesaplar rapora girer; eşlenmemiş hesap gösterilmez.
Alt defter türleri: cari alacak ve cari borç açık kalemleri (o tarihteki tutarlarıyla), banka ve kasa hesabının o tarihe
kadarki hareket bakiyesi, stok.

Her satır bir para birimidir; farklı para birimleri toplanmaz ve çevrilmez. Fark sıfırsa satır "Eşit", sıfır değilse
"Fark" olur; tolerans yoktur. Alt defter okunamıyorsa (yetki yoksa, eski kayıtta tarih kanıtı eksikse ya da kaynak bağlı
değilse) satır "Okunamadı" olur ve tahmini bir tutar gösterilmez.

Stok satırı, mizandaki stok hesabını stoğun **güncel** değeriyle karşılaştırır (prova-2 kararı; tarihli stok değeri
Ocak'ta gelecek). Seçilen tarih bugünden farklı olsa da satır yine karşılaştırılır, ama değerleme dayanağı "Güncel"
(`valuationBasis = Current`) olarak ve stok değerinin okunduğu an (`subledgerReadAtUtc`) ile gösterilir; diğer satırlar
"Tarihli" (`AsOf`) kalır.

Stok değeri üç parçanın toplamıdır ve parçalar satırda ayrı görünür: **elde** (şirketin kendi deposundaki mal, mevcut
ortalama maliyetle), **dışarıda** (fasoncuda ya da konsinyede duran şirket malı, oraya gönderildiği transferdeki kayıtlı
maliyetle) ve **yolda** (gönderilmiş ama teslim alınmamış transfer, gönderimdeki maliyetle). Yeni bir değerleme formülü
yoktur. Yalnız TL karşılaştırılır: TL toplamı karşılaştırmadan önce bir kez kuruşa (muhasebe fiş tutarının ayarlardaki
ondalık sayısına) yuvarlanır ve tolerans yoktur; kuruşun altındaki fark bu yüzden "Fark" sayılmaz, 1 kuruş ve üstü
görünür. Yuvarlanmamış tam değer de satırda gösterilir. USD değerlemesi bilgi olarak görünür, karşılaştırmaya girmez.
Bir parçanın maliyeti bilinmiyorsa (örneğin maliyeti olmayan stok ya da gönderim maliyeti kaydı olmayan transfer) stok
satırı "Okunamadı" olur ve eksik toplam gösterilmez; bilinen parçalar yine görünür. Stok tarafını görmek için ayrıca
stok maliyetini görme izni (`inventory.average-cost.read`) gerekir; yoksa satır "Okunamadı" (yetki) görünür.

Kontrol hesabı satırını yetkili kişi ekler, pasife alır ya da yeniden etkinleştirir. Hesap, etkin onaylı hesap planında
olmalıdır. Bir hesabın tek etkin satırı olur. Banka ve kasa satırı tek bir banka ya da kasa hesabını gösterir. Rapor kayıt
yazmaz ve hiçbir işlemi durdurmaz. Ekran sonraki sürümde gelecektir.
