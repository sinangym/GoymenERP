# Tamamlama planı — kesinleşmiş kullanıcı kararları (19 Aralık 2026)

Bu dosya yalnız Sinan Göymen'in 19 Aralık 2026'da verdiği kararları kaydeder. Plan önerileri, denetim önerileri ve ajan çıkarımları karar değildir ve burada yer almaz.

Bu kayıt `KARAR_SICILI.md`'ye işlenmemiştir. Sicile işlenmesi ayrı bir değişiklik ve iki bağımsız belge incelemesi ister.

## K-01 Yapay zekâ
Açılışta yapay zekâ kapalı kalır. Mevcut AI çalışması korunur, ayrı takvimle ilerler. #1466 ve #1467 bekler.

## K-02 Codex
Codex yalnız bağımsız doğrulayıcı, finansal hesap denetçisi, ekran–API eşleşme incelemecisi ve ikinci kod incelemecisidir. Yazma yetkisi yoktur. Kod veya test yazmaz, test çalıştırmaz; depoya, panoya veya Issue'ya yazmaz; PR açmaz. Bulguları koordinatör kaydeder. AG-035 için Codex yazarlığı önerisi kaldırıldı.

## K-03 Kalite kuralları
Mevcut kalite kuralları sürer. Finans, muhasebe, yetki, veritabanı ve stok işlerinde iki bağımsız inceleme ve test kanıtı gerekir.

## K-04 Bağlantı ve talepler
100 t bağlantı satış sözleşmesinde izlenir. Ürün belirleme ve sevk talepleri bağlı siparişin içinde ayrı ve sürümlüdür. Aynı miktar iki kez düşülmez. 20 t talep 22 t olursa yalnız 2 t fark işlenir; kalan 78 t olur. Fiziksel stok kesin sevkte düşer. Ayrı ön sipariş modülü yoktur.

## K-05 Belge ve yazdırma
Yalnız asıl dekont, hazırlayan kontrol edip onaya başarıyla gönderdiğinde, bir kez otomatik yazdırılır. Yapay zekâ kapalıyken çalışır. Kuyruğa alma ve fiziksel baskı ayrı kaydedilir. Yeniden deneme ikinci finans hareketi veya ikinci otomatik baskı üretmez. Baskı hatası görünür olur ve onay akışını durdurmaz.

## K-06 Zorunlu kapsam
Zorunlu görev sayısı 70'tir: 62'si 25 Aralık kesimine kadar, 8'i sonraki aşamalarda planlıdır. Bu sayı 70 işletme kabul maddesinden ayrı izlenir. Otomatik erteleme yoktur.
- AG-062, AG-064, AG-065, AG-067 zorunludur.
- AG-078: tahsilat, ödeme, çek/senet ve mahsup fiş kaynakları canlıdan önce.
- AG-081: dar çekirdek canlıdan önce — faturalanmamış kesin sevkin tam iptali; sevkiyat sorumlusu talep eder, satış müdürü bağımsız onaylar. Kısmi ve faturalı düzeltme Ocak'a kalır.
- AG-079, AG-108, AG-109, AG-110, AG-111, AG-112, AG-113 hemen yapılır, açılışta kaymaz.
- Yanlış sevkiyatın varsayılan düzeltmesi müşteri iadesi değildir.

## K-07 Takvim
Kod kesimi 25 Aralık akşamı; prova-2 26–27 Aralık; kabul ve düzeltme 28–30 Aralık; dur/devam 31 Aralık; yükleme ve mutabakat 1–3 Ocak; kullanım 4 Ocak 2027. Güvenlik, finansal bütünlük ve kabul gevşetilmez. Açık P0/P1 kabul hatasına istisna yoktur. Diğer her kaçırma sebep, etki, geçici yöntem, sahip ve kesin bitiş tarihiyle ayrıca kullanıcıya gelir. 1 Şubat yalnız alternatiftir.

## K-08 / K-09 / K-10
K-08: #1450–#1455 tek yeni oturuma devir hazırlanır, başlatılmaz. K-09: pano ve devir tasarımı doküman olarak tutulur. K-10: #1440 netleştirilir; yeni FX geliştirmesi yoktur.

## K-11 Mikro
Ürün Mikro Jump. Entegrasyonun tamamlanması hedeflenir. Genel elle aktarım istisnası yoktur; elle aktarım yalnız ayrı onay, mükerrer önleme, günlük mutabakat, sahip ve bitiş tarihiyle olur. Hesap eşlemesi mali müşavir onayı ister. Gerçek şirket verisi GitHub'a veya AI oturumlarına yüklenmez.

## Diğer
- İlk prova 21–22 Aralık sentetik veriyle yapılır; çalıştırmadan önce ortam, sürüm, kapsam, veritabanı etkisi, geri dönüş, başarı ölçütü ve maliyet onaya sunulur. Çalışmayan veya kısmen çalışan prova başarılı sayılmaz.
- Kapasite: plan A (iki ek oturum), 25 Aralık denenir. Oturumlar O-3 onayından önce açılmaz. Ücretli ek kaynak kullanılmaz.
- AG-080 70 zorunlu görevin dışındadır; ayrı karar olarak sunulacaktır. Elle düzeltme veya erteleme onaylı sayılmaz.
- 19 Aralık onayı yalnız O-1, O-2, O-5 ve O-9 içindir. Genel START-GO verilmedi.
- 19 Aralık ikinci onay: O-3 kademeli — yalnız 20 Aralık A (AG-079, AG-108, AG-109, AG-110) ve B (AG-111, AG-112, AG-113) oturumları; ayrı görev dalı ve dosya sınırı; birleştirme, yeni test yürütme, canlı değişiklik, migration uygulama ve ücretli kaynak yetkisi içermez. O-8: yalnız prova-1 hazırlığı; yürütme ayrı onay. O-4, O-6, O-7 bekler; CC-005 bekler. #1468 taslak kalır.
- Codex kullanıcının kendi hesabından ayrı oturumda başlatılır; Claude ortamında Codex kurulumu veya oturum açma yapılmaz.
