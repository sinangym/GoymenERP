---
kimlik: RK-SATIS-BAGLANTI-VE-TALEPLER
baslik: Bağlantı (sözleşme miktarı) ve sürümlü sevk talepleri
durum: uygulanmadi
yetki: sales.contracts.write, sales.orders.delivery-schedule.write
kanit: src/backend/GoymenERP.Api/Endpoints/SalesEndpoints.ContractCommitments.cs | /{id:guid}/commitment
kanit: src/backend/GoymenERP.Api/Endpoints/SalesEndpoints.ShipmentRequests.cs | /{id:guid}/lines/{lineId:guid}/shipment-requests
---
Bağlantı satış sözleşmesinde izlenir: onaylı (etkin) bir sözleşmeye bir kez bağlantı miktarı yazılır (ör. 100 t). Sipariş
satırı bağlantıya bir miktarla bağlanır; satırın ürünü olduğu için bu, o payın ürün belirlemesidir. Bağlı satırların toplamı
bağlantıyı aşamaz; sunucu reddeder ve aşım için ayrı ticari revizyon gerekir. Kalan = bağlantı − bağlı (ürün bekleyen pay).

Her tahsisin kimliği sabittir, değişiklik yeni sürümdür ve yalnız son sürüm sayılır. 20 t tahsis 22 t yapılırsa yalnız 2 t
fark düşer, kalan 78 t olur. Geri çekme kalanı geri açar; sipariş iptal edilir ya da satır kaldırılırsa tahsis serbest
kalır, sipariş/satır kapanırsa yalnız sevk edilen kısım bağlı kalır. "Bağlantı kalan" raporu aynı sayıyı verir.

Sevk talebi onaylı bir sipariş satırının teslimini ister (miktar, istenen tarih, adres). Talep stok düşürmez; fiziksel stok
yalnız kesin sevkte düşer. Bir satırın talepleri satır miktarını aşamaz. Talebin kimliği sabittir, değişiklik yeni
sürümdür. 8 t talep, 5 t sevk sonrası açık talep 3 t'dir; kalan geri çekilince satır hakkı geri açılır.

Ekranlar kabuk beyanı yayınlanana kadar görünmez. Bağlantı ve talep için ayrı yetki adları açılmadı (mevcut sözleşme ve
termin yetkileri kullanılıyor; karar bekliyor).
