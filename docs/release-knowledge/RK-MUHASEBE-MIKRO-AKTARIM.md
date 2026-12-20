---
kimlik: RK-MUHASEBE-MIKRO-AKTARIM
baslik: Mikro aktarımı: aktarım satırı, parti ve Mikro fiş no geri yazımı
durum: uygulanmadi
yetki: accounting.mikro-export.read
kanit: src/backend/GoymenERP.Api/Endpoints/AccountingEndpoints.MikroExport.cs | /api/v1/accounting/mikro-export
---
Onaylı her muhasebe fişi için bir aktarım satırı tutulur. Satır Hazır, Dosyada (aktarım partisine girdi), Mikro'da
(Mikro fiş numarası yazıldı) veya Reddedildi (gerekçeli) durumundadır. Kaynak türünün kayıt sahibi tanımsızsa, Mikro'da
tutuluyorsa, hesabın Mikro planında kodu yoksa ya da Cari'nin Mikro kodu boşsa satır gerekçesiyle kuyruğa düşer.

Aynı Mikro fiş numarası aynı yıl içinde ikinci bir fişe yazılamaz; başka yılda yeniden kullanılabilir. Yıl, ERP
fişinin muhasebe tarihinin yılıdır (belge tarihi değil; ayrı bir mali yıl tanımı yoktur). Örneğin 31 Aralık 2026 ve
2 Ocak 2027 tarihli iki fişe aynı numara tek seferde yazılabilir, ama 2026 tarihli iki fişe aynı numara yazılamaz.
Yanlış numara gerekçeyle düzeltilir ve denetim kaydında kalır; düzeltmede de yalnız o fişin kendi yılına bakılır. Ters fiş ve düzeltme fişi kendi satırıyla gider, asıl satır silinmez;
bağlı olduğu fiş Mikro'ya ulaşmadan partiye giremez ve kuyrukta bekler.

Kayıt sahibi ERP'den Mikro'ya geçerse, geçiş tarihinden önceki henüz aktarılmamış fişler ERP'den gitmeye devam eder;
sahip geçmişi listede görünür. Fatura dışı fişte (tahsilat) cari kodu kaynak belgenin carisinden alınır. Cari
satırı fişin kendi onaylı kayıt kuralından ve onaylı hesap eşlemesinden tanınır; tahsilatın carisi okunamazsa, kuralda cari
satırı yoksa ya da Mikro kodu boşsa fiş gerekçesiyle kuyrukta kalır. Carisi olmayan kaynak türlerinde (gider ödemesi,
transfer) kuralın ve eşlemenin cari saymadığı bir satır cari kodu olmadan gidebilir; bu konu karar beklemektedir. Kaynak
türü adlandırılamayan ve ne kuralda ne eşlemede cari satırı olan fiş de cari kodsuz Hazır olur; ekran bu satırda uyarı gösterir.

Muhasebe → Mikro aktarım ekranında sekmeler Hazır, Kuyruk (eksik), Dosyada, Mikro'da ve Reddedildi'dir. Kuyruktaki fiş
satırında eksik nedeni, ilgili hesap ve cari (yalnız ilgili okuma yetkisi olan kişiye) ve kimin tamamlayacağı görünür.
Cari Mikro kodu eksikse ve kişinin cari kartında kod düzenleme yetkisi varsa "Eksik bilgiyi tamamla" cari kartını açar;
geri dönüldüğünde aynı şirketin aynı fişi güncel sürümüyle yeniden değerlendirilir. Hesap kodu eksikliği için bugün
yetkili bir ekran yoktur; geçmiş eşleme eksikliğinde yeni eşleme geçmiş fişe uygulanmaz, fiş gerekçesiyle bekler.
Hazır fişleri kullanıcı kendisi seçer ve paket oluşturur; seçimden sonra uygunluğunu yitiren fiş varsa paket hiç
oluşmaz, düşen fiş yeni durumuyla gösterilir ve yeni seçim istenir. Hazırla adımı 403 verirse Mikro aktarım yönetme
yetkisinin yanında Cari okuma ve Finance tahsilat okuma yetkisi de gerekebilir. Dosya biçimi sonraki dilimdedir; ekran
kabukta aşamalıdır ve yetki ataması henüz yoktur, bu yüzden not pakete girmez.
