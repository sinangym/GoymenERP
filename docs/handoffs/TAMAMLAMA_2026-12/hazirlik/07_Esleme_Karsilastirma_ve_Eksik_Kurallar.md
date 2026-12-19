# S-3 şablonu ile 29 satırlık eşleme formunun karşılaştırması

Öneri kodları mali müşavir onayı değildir. Gerçek hesap planı ve doldurulmuş eşlemeler yalnız yetkili şirket ortamında kalır; GitHub'a ve AI oturumlarına gönderilmez.

## Kapsam karşılaştırması
| Başlık | S-3'te | 29 satırlık formda |
|---|---|---|
| Satış faturası: alacak, gelir (çelik/hizmet/hurda/ihracat), KDV oranları, tevkifat | Var (Fatura_Esleme, ayrı oran satırları) | Var |
| Alış faturası: borç, stok 150/153/157, gider, KDV oranları, tevkifat | Var | Var |
| SMM ticari mal / mamul | Var | Var |
| Gider kalemleri ve 7/A bölüm × kalem matrisi | Var (Gider_Kalemleri, Gider_7A) | Tek satır (S-3'e yönlendirir) |
| Leasing bileşenleri | Var (Leasing) | Tek satır |
| Avans, kasa, banka, çek/senet, kredi, diğer alacak/borç | Var (Diger_Hesaplar, yalnız ana hesap) | Var |
| Stok çıkış maliyeti stok tarafı, üretim maliyet farkı | Yok | Var ("sabit eşleme yok") |
| Döviz bozdurma ve kur farkı kâr/zarar | Yok | Var |
| Mutabakat kontrol hesapları | Yok | Var |
| Tedarikçi iadesi (iade faturası) | Yok | Var (AG-080'e bağlı) |

## Her iki belgede de eksik olan kurallar
| Konu | Eksik kural | Ayrı eşleme satırı gereken kırılım |
|---|---|---|
| Müşteri iadesi (satış iade faturası) | Satıştan iadeler hesabı, KDV ters kaydı, alacak azalışı | KDV oranı başına; ürün tipi (çelik/hizmet/hurda); ihracat |
| Tedarikçiye ödeme | Satıcı borcu ↔ banka/kasa | Banka hesabı başına; para birimi başına |
| Mahsup | Hangi hesap çiftlerinin mahsup edilebileceği (avans ↔ fatura, alacak ↔ borç) | Avans türü (alınan/verilen); para birimi |
| Ret ve ters fiş | Ters fiş orijinal fişin hesaplarını mı kullanır, yoksa ayrı hesap mı? Dönem kapalıysa ne olur? | Kaynak türü başına |
| Çek/senet hareketleri | Portföye giriş, tahsile verme, ciro, tahsil, ödeme, karşılıksız, iade | Hareket türü × çek/senet × alınan/verilen; banka (tahsil/teminat) |
| İade faturası (tedarikçiye) | Satıcı borcu azalışı, alış iadeleri veya stok hesabı, indirilecek KDV düzeltmesi | KDV oranı; satır amacı (üretim girdisi/aynen satış/hurda) |
| Ödeme planı | Taksit/vade kendisi fiş üretmez; avans mahsubu ve vade farkı kuralı | Para birimi |
| Kur farkı (dövizli kalemler) | Kur farkı geliri/gideri, değerleme | Para birimi; gerçekleşen/değerleme |
| Banka masraf/komisyon | Masraf hesabı ve KDV/BSMV | Banka başına |

## Eşleme bulunmadığında sistem davranışı (öneri; karar değildir)
1. Fiş üretilmez; varsayılan, tahmini veya "geçici" hesap kullanılmaz.
2. Kaynak kayıt "eşleme bekliyor" kuyruğuna düşer; eksik anahtar (amaç + kırılım) ekranda görünür.
3. Fiş satırları bir bütündür: bütün borç ve alacak satırları eşlenmeden hiçbir satır yazılmaz.
4. Aynı kaynak kimliği ve sürümü için en çok bir fiş (idempotency); eşleme sonradan girilince kuyruk yeniden işlenir, ikinci fiş oluşmaz.
5. Operasyonel kayıt (fatura, iade, açık kalem) durmaz; yalnız muhasebe fişi bekler.
6. Fazla ödeme önleme: bir tedarikçide onay bekleyen iade veya eşleme kuyruğunda kayıt varsa, ödeme önerisi "açık bakiye − bekleyen iade" ile hesaplanır, aşan ödeme onaycıya engel/uyarı olarak görünür (engel mi uyarı mı: karar).
7. Mikro'ya aktarım: eşlemesi olmayan kaynak aktarılmaz; aktarım raporunda ayrı listelenir.

## Mikro Jump doğrulama durumu
- Sürüm: lisans bilgisi paylaşılmadan teyit edilecek (sürüm ekranının yalnız sürüm numarası görünen kısmı).
- 081018 (dışa aktarma) ve 081017 (içe aktarma) menülerinin kurulu sürümdeki karşılığı **doğrulanmadı**.
- İçe aktarımın kabul ettiği kolonlar **doğrulanmadı**. Dışa aktarma örneği içe aktarma kanıtı sayılmaz.
- Doğrulama yöntemi: test şirketinde, sentetik bir fişin bütün borç ve alacak satırlarıyla birlikte dışa aktarma → aynı dosyanın test şirketine içe aktarılması → satır satır karşılaştırma. Bu aşamada Mikro'ya veri aktarılmaz; bu deneme ayrı onay ister.
