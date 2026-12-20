---
kimlik: RK-FINANS-SIRKET-KARTI
baslik: Şirket kredi kartı: limit, harcama fişleri, ekstre ve ekstre ödemesi
durum: yayinda
yetki: finance.company-cards.read
kanit: src/backend/GoymenERP.Api/Endpoints/FinanceEndpoints.CompanyCards.cs | /proposals/{id:guid}/approval
kanit: src/backend/GoymenERP.Api/Endpoints/FinanceEndpoints.CompanyCards.cs | /statement-payments
kanit: src/frontend/goymen-erp-web/src/finance/CompanyCardsPage.tsx | CompanyCardsPage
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

Tedarikçi faturası şirket kartıyla ödenebilir: fatura taksiti (tedarikçinin açık borcu) seçilir, tutar ve ödeme günü
girilir. Tedarikçinin borcu o tutar kadar kapanır, borç karta geçer; para hareketi oluşmaz. Banka kart ekstresini
tahsil ettiğinde ödeme ekstre ödemesiyle kaydedilir. Bu harcama ekstreye fiş gibi girer; gider faturada kaldığı için
ikinci kez gider sayılmaz. Tedarikçinin cari ekstresinde "Şirket kartıyla ödendi" satırı görünür. Ekstreye girmemiş
bir kart ödemesi iptal edilirse tedarikçinin borcu iptal günüyle geri gelir. Kartla ödenmiş bir faturanın iptali ve
bakiye devri bu ekranlardan yapılamaz (kart ödemesi iptal edilmiş olsa da; düzeltme iade faturasıyla yapılır). Dövizli
tedarikçi borcu aynı dövizdeki kartla kapatılabilir; kapanışta gerçekleşen kur farkı cari mahsuptaki kuralla, harcama günü
TCMB döviz satış kuruyla hesaplanıp kaydedilir ve kur farkı raporunda "Şirket kartı" kaynağıyla görünür; kart ödemesi iptal
edilirse kur farkı da ters kayıtla geri alınır. Kartın borcu dövizli kalır. Tedarikçi borcunun devredilmiş ya da DBS'ye
yansıtılmış kalemi kartla ödenemez. Kartla fatura kapatmak için kayıt yetkisinin yanında kart onay yetkisi de gerekir.

Kesim günü, son ödeme günü kuralı ve gecikme uygulaması henüz karara bağlanmadı; ekstre tarihleri her ekstrede elle girilir.

Ekran Finans menüsünde "Şirket kartları" adıyla açılır. Listede kart adı ve son dört hane, banka, ödeme hesabı, para
birimi, limit, kullanım ve kalan limit görünür; limit aşıldıysa uyarı yazar. Onay bekleyen öneriler ayrı tabloda durur;
onay yetkisi olan kişi başkasının önerisini onaylar ya da gerekçeyle reddeder. Yeni kart önerisinde para birimi seçilir;
ödeme hesabı listesinde yalnız o para birimindeki onaylı ve para hareketine açık banka hesapları çıkar.

Kart ayrıntısında harcama fişleri, ekstreler ve bağlı ödemeler listelenir. Kayıt yetkisi olan kişi masraf türü seçerek
fiş kaydeder ya da "kartla ödenen tedarikçi faturası" seçip listeden faturayı seçer; fatura listesi cari ekstre tutarlarını
görme yetkisi de ister. Ekstre kesim ve son ödeme günü elle girilerek oluşturulur. Ekstre ödemesi bağlanırken yalnız karta
tanımlı hesaptan, "kart ekstresi ödemesi" masraf türüyle kaydedilmiş ve onaylanmış ödemeler listelenir. Tutarları sunucu
hesaplar; ekran hesap yapmaz.
