---
kimlik: RK-FINANS-SIRKET-KARTI
baslik: Şirket kredi kartı: limit, harcama fişleri, ekstre ve ekstre ödemesi
durum: yayinda
yetki: finance.company-cards.read
kanit: src/backend/GoymenERP.Api/Endpoints/FinanceEndpoints.CompanyCards.cs | /proposals/{id:guid}/approval
kanit: src/backend/GoymenERP.Api/Endpoints/FinanceEndpoints.CompanyCards.cs | /statement-payments
---
Şirket kredi kartı bir bankanın verdiği karttır. Kart banka, bankadaki şirket hesabı, kart adı, kart numarasının yalnız son
dört hanesi, para birimi ve limitle açılır. Kart numarasının tamamı saklanmaz.

Kart açma, limit değiştirme ve kartı kapatma bir öneridir; başka bir kişi onaylar ya da gerekçesiyle reddeder. Öneren
kendi önerisini onaylayamaz. Ekstresine girmemiş harcaması ya da ödenmemiş ekstresi olan kart kapatılamaz.

Kartla yapılan her harcama fişiyle kaydedilir: tarih, tutar, belge numarası, harcayan kişi ve masraf türü. Kullanım,
kaydedilmiş harcamalardan ekstreye bağlanan ödemelerin düşülmesiyle bulunur; kalan limit limitten kullanımın düşülmesidir.
Limit aşılırsa kayıt engellenmez, uyarı gösterilir. Ekstreye girmemiş bir harcama gerekçesiyle iptal edilebilir.

Bankanın ekstresi geldiğinde ekstre tarihi ve son ödeme tarihiyle oluşturulur; o tarihe kadar ekstreye girmemiş bütün
harcamalar ekstreye girer ve toplamı hesaplanır. Ekstre ödemesi yeni bir para hareketi üretmez: ödeme masraf ödemesi
ekranından banka kaynağıyla, kartın ödeme hesabından ve Ayarlar'da "kart ekstresi ödemesi" olarak işaretlenmiş masraf
türüyle kaydedilir, burada ekstreye bağlanır. Gider harcama fişlerinde kalır; bu masraf türü ikinci kez gider sayılmaz,
kart borcunun kapanmasıdır. Masraf türü listesinde bu işaret yalnız bir kayıtta olabilir ve kayıt oluşturulurken verilir. Yalnız ekstreden sonra kaydedilmiş, kartla aynı para
biriminde, açık tutarı aşmayan bir banka masraf ödemesi bağlanabilir; bir ödeme yalnız bir kez bağlanır. Bağlanan ödeme
sonradan reddedilirse ekstrede açık tutar geri gelir. Kayıtlar silinmez.

Kesim günü, son ödeme günü kuralı ve gecikme uygulaması henüz karara bağlanmadı; ekstre tarihleri her ekstrede elle girilir.
