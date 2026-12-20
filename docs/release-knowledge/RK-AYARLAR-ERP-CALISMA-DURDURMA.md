---
kimlik: RK-AYARLAR-ERP-CALISMA-DURDURMA
baslik: Mutabakat grubunda kayıt girişini durdurma ve yeniden başlatma
durum: yayinda
yetki: settings.transition-stop.manage
kanit: src/backend/GoymenERP.Api/Endpoints/SettingsCompanyPolicyEndpoints.Transition.cs | "/transition-control/groups/{transitionGroup}/versions"
kanit: src/backend/GoymenERP.Api/Endpoints/SettingsCompanyPolicyEndpoints.Transition.cs | "/transition-control/auto-stop/versions"
kanit: src/backend/Modules/Settings/GoymenERP.Modules.Settings.Application/Contracts/V1/SettingsTransitionControlV1.cs | "transition_group_stopped"
---
Mizan ile alt defter mutabakatı dört grubu ayrı karşılaştırır: cari, banka, kasa ve stok. Bir grupta açıklanamayan fark
çıkarsa yetkili kişi yalnız o grubun ERP'deki kayıt girişini durdurabilir; o grubun kayıtları Mikro'da sürer. Diğer
gruplar, muhasebe fişleri ve siparişler açık kalır. Örneğin bankada fark varsa yalnız banka hareketi
(banka ödemesi, tahsilat, virman, kredi hareketi) girişi durur; stok girişi ve fatura kesimi sürer.

20 Aralık 2026 kararıyla şu işlemler de kendi gruplarına bağlandı. Cari durunca satış, alış ve fason hizmet faturasının
kesinleştirilmesi (cariye yazdığı için), resmî fatura dosyasının uygulanması ve gerçekleşen kur farkının
tamamlanması durur. Döviz bozdurmanın defter değeri kararı ("Onaylarım" dahil) banka ya da kasa durunca durur. Stok
durunca tedarikçi iadesi maliyet istisnasının onayı (reddi açık), üretim emrinin kapatılması, yeniden açılması,
maliyetinin tanınması ve proses firesi bildirimi durur. Müşteri iade faturasının ve alış faturasının kesinleştirilmesi
stok ya da cari durunca durur (alış faturası stok ortalama maliyetini değiştirir; aynı kararın uygulaması). Bakiye ya da
değer yazmayan işlemler açık kalır: sayım ve hurda kaydı, ayırma, etiket sınıflama (etiket dönüşümü stokta), transfer
belgesi, irsaliye, yükleme, tartım, ekstre eşleştirmesi, resmî fatura kayıtları ve onayları, ek maliyet, hizmet kabulü,
siparişsiz kabul, kg dışı sarf, yarı mamul ölçümü. Banka ile kasa seçilen hesaba göre ayrılmaz ("ikisi birlikte",
bugünkü davranış); bu, seçenek kartı kararıyla uygulandı, #1189 kaydı açık. Bozdurmanın banka ve kasa ile durması da
buna bağlıdır.

Her grup ayrı ayrı durdurulur ve yeniden başlatılır. Her seferinde gerekçe yazılır ve kim, ne zaman, neden bilgisiyle
sürüm olarak saklanır. Hiç kayıt yoksa grup açıktır (önceki davranış sürer). Durdurma şirket bazındadır; başka şirketin
kayıtlarını etkilemez.

İki grubu birden etkileyen bir işlem (örneğin bankaya gelen müşteri tahsilatı hem banka hem cari) iki gruptan biri
durdurulmuşsa reddedilir. Hesabın banka mı kasa mı olduğu seçilen işlemler (tahsilat, elle ödeme, masraf ödemesi, açılış
bakiyesi) ikisinden biri durdurulmuşken de reddedilir. Aynı kural "Onaylarım" ekranından verilen onaylarda da geçerlidir
(örneğin stok durmuşken sayım onayı da durur). "Onaylarım"daki bir ret, aynı kaydın kendi ekranındaki ret düğmesiyle
birebir aynı davranır: bakiye ya da stok yazmayan bir ret (ör. mal kabul
partisinin reddi) grup durmuşken de iki yerden de verilebilir; kendi ters kaydını yazan ret (ör. kasa
tahsilatının reddi) ve sayım gibi onay ile reddin tek işlemde verildiği kararlar grup
durmuşken iki yerden de durur. Kararın onay mı ret mi olduğu anlaşılamazsa onay gibi davranılır. Reddedilen işlem "mutabakat grubu durduruldu" uyarısıyla döner,
uyarı hangi grubun durduğunu söyler ve hiçbir şey yazılmaz. Durdurulmuşken daha önce başarılı olmuş bir işlemin aynı
istekle tekrar gönderilmesi de reddedilir; grup yeniden başlatılınca aynı istek ilk cevabını yeniden alır. Grupların
durumu okunamazsa bu işlemler güvenli tarafta kalır ve genel "hizmet kullanılamıyor" cevabı döner; işlemi yapan modülde
hiç yetkisi olmayan kişi de, grubun durduğunu öğrenmeden genel "erişim reddedildi" cevabını alır. Raporlar ve listeler her
zaman açıktır. Durdurma yalnız ekrandan ve API'den gelen kayıtları keser; arka planda çalışan işler ve sistemler arası
aktarımlar durdurmadan etkilenmez.

Otomatik durdurma ayrı bir ayardır ve kapalı başlar. Açılırsa, bugünün tarihli mutabakat raporunu durdurma yetkisi olan
biri açtığında fark çıkan grubu sistem kendisi durdurur (yalnız farklı grubu); gerekçede raporun tarihi, grup ve rapor
kanıtı yazar. Geçmiş ya da ileri tarihli rapor hiçbir şeyi durdurmaz. Otomatik durdurma açıkken elle yeniden başlatılan
grup, fark sürdükçe bir sonraki raporda yeniden durur. Kapalıyken fark yalnız raporda görünür, hiçbir şey durmaz.

Hangi kişinin durduracağı henüz belirlenmedi; yetki hiçbir role verilmedi. Ekran sonraki sürümde gelecektir.
