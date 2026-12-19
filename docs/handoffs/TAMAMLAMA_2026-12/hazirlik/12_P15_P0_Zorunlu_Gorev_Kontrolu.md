# P15 P0 kayıtlarının zorunlu görevlerle kontrolü (R7 düzeltmesi, 19 Aralık 2026)

Satır satır yeniden sayıldı. Kaynaklar: P15 `F_Merkez_Kart_Dizini.csv` (81 P0; her satırda iş paketi, sorumlu önerisi, korunacak kabul ve sınır var), v2 görev envanteri ve bu pano. Tam tablo: `12_P15_P0_81_Uzlastirma.csv`.

**R6 sayım hatası düzeltildi:** R6 notu "konu adayı bulunmayan 36 kayıt" diyordu; bu 36, aşağıdaki 2. ve 4. grubun toplamıdır (7 + 29). Doğrudan bağı olmayan 64 kayıt ise 3. ve 4. grubun toplamıdır (35 + 29). İki sayı toplanmaz. Zorunlu görev sayısı 72 ve 70 işletme kabul maddesi bu sayımlardan ayrıdır; pano 64 görevi kesime kadar planlar, bu da bağlantısız 64 P0 ile aynı liste değildir.

| Grup | Adet |
|---|---:|
| Zorunlu göreve doğrudan bağlı | 10 |
| Yalnız zorunlu olmayan göreve doğrudan bağlı | 7 |
| Doğrudan bağ yok, konu adayı var | 35 |
| Doğrudan bağ ve konu adayı yok | 29 |
| **Toplam** | **81** |

Kurallar: 36 yeni görev açılmadı. Hiçbir kayıt topluca kapsam dışı sayılmadı; 81 kayıt açılış değerlendirmesinde kalır. Kabul kartına (AG-068…AG-077 gibi CODEXD doğrulama görevleri) bağlanmak kod düzeltmesini tamamlamaz. Konu adayı ve R7 önerileri yeni görev, yetki, kapsam dışı kararı veya tamamlanma kanıtı değildir. Hiçbir satırda bugün sınanmış sürüm ve güncel kanıt yoktur; P15 sonuçları eski sürüme aittir.

## Gerçek uygulama boşlukları (2–4. gruplar)
- Kod/uygulama veya karar+kod gerektiren: **52** kayıt.
- Bunlardan uygulama sahibi hiçbir şeride düşmeyen: **15** — MRK-043, MRK-057, MRK-067, MRK-181, MRK-205, MRK-208, MRK-225, MRK-231, MRK-233, MRK-234, MRK-235, MRK-251, MRK-255, MRK-399, MRK-452.
- Hazırlık/kanıt eksikliği (insan, ortam, prova, yedek, CC-005, sayım): **19** kayıt (1. gruptan MRK-008 ayrıca).

| MRK | Konu | Grup | Uygulama sahibi (öneri) | İnceleme önerisi | Açık karar |
|---|---|---|---|---|---|
| MRK-004 | Ayrı ters kayıt onay sayfasında okuma bağımlılığı | 3 | C (muhasebe köprüsü) | AG-007 | — |
| MRK-022 | Kesinleşmiş müşteri iadesi için muhasebe olay bağlantısı | 3 | C (muhasebe köprüsü) | AG-067 | — |
| MRK-037 | Grup içi ay sonu mutabakatı | 3 | Açılış/mutabakat şeridi | AG-025 | — |
| MRK-043 | Eksik tartımı artırma ve ikinci kişi onayı | 4 | Üretim–fason–stok şeridi (H yalnız AG-041 ile açılıyor; sahip belirlenmedi) | AG-069 (72 dışında) | Üretim hatlarının fiilî kullanımı |
| MRK-051 | Masraf onayı ters sırada | 3 | Masraf şeridi | AG-024 | — |
| MRK-057 | 100 ve 101. tahsise erişim | 4 | Lojistik sahibi belirlenmedi | AG-071 (72 dışında) | — |
| MRK-067 | Ortak Mikro kodunda kg maliyeti | 4 | Stok/maliyet sahibi belirlenmedi | AG-068 (72 dışında), AG-025 | — |
| MRK-129 | SAT-D475 satış aşım kararı | 4 | E (Satış) | AG-070 (72 dışında), AG-049 | — |
| MRK-138 | Depo tesliminde önce fatura | 4 | E (Satış) | AG-060 (72 dışında) | — |
| MRK-141 | İade adedi ve kg hassasiyeti | 4 | E (Satış) | AG-020, AG-077 (72 dışında) | — |
| MRK-143 | İade sonrası brüt ve net teslim | 4 | E (Satış) | AG-049, AG-122 (72 dışında) | — |
| MRK-155 | Karma siparişte bölüm ve limit onayları | 3 | G (Satın alma, 22 Aralık) | AG-031 | — |
| MRK-161 | Fazla teslimin kalan miktarda durması | 4 | G (Satın alma, 22 Aralık) | AG-044, AG-072 (72 dışında) | — |
| MRK-162 | Ürün faturasının amacı için elle seçim | 4 | G (Satın alma, 22 Aralık) | AG-011, AG-101 (72 dışında) | — |
| MRK-169 | Onaylı 9/10 miktar farkı ve maliyet | 4 | G (Satın alma, 22 Aralık) | AG-073 (72 dışında), AG-101 (72 dışında) | — |
| MRK-181 | Sayımda tahsisli adedin korunması | 4 | Stok/maliyet sahibi belirlenmedi | AG-054 | — |
| MRK-205 | Kantar fazla kg hesabında değişebilen stok kesiti | 2 | Lojistik sahibi belirlenmedi | AG-063 (72 dışında), AG-070 (72 dışında) | Kantar fazla kg için sabit stok kesiti kuralı |
| MRK-208 | Satış kantar farkı politika bağlantısı | 2 | Lojistik sahibi belirlenmedi | AG-063 (72 dışında), AG-070 (72 dışında) | Satış kantar farkı politikası ve eşik |
| MRK-225 | Ortak Mikro kodunda kg maliyeti | 4 | Stok/maliyet sahibi belirlenmedi | AG-068 (72 dışında), AG-025 | — |
| MRK-231 | Sıralı bant taslağının onayı için gereken net en formdan taşınmıyor | 4 | Üretim–fason–stok şeridi (H yalnız AG-041 ile açılıyor; sahip belirlenmedi) | AG-069 (72 dışında) | Üretim hatlarının fiilî kullanımı |
| MRK-233 | Soğuk hadde planı için zorunlu fire girdisi | 4 | Üretim–fason–stok şeridi (H yalnız AG-041 ile açılıyor; sahip belirlenmedi) | AG-069 (72 dışında) | Soğuk hadde hattının tesiste fiilen kullanımı |
| MRK-234 | TUB-004 birim kg hassasiyeti | 4 | Üretim–fason–stok şeridi (H yalnız AG-041 ile açılıyor; sahip belirlenmedi) | AG-020, AG-069 (72 dışında) | Üretim hatlarının fiilî kullanımı |
| MRK-235 | Boy kesme motorunun açık reddi plan onayında tekrar sınanmıyor | 4 | Üretim–fason–stok şeridi (H yalnız AG-041 ile açılıyor; sahip belirlenmedi) | AG-069 (72 dışında) | Üretim hatlarının fiilî kullanımı |
| MRK-251 | Müşteri malının sipariş bağı olmadan tahsis edilebilmesi | 4 | Üretim–fason–stok şeridi (H yalnız AG-041 ile açılıyor; sahip belirlenmedi) | AG-042, AG-076 (72 dışında) | — |
| MRK-255 | Giden fason kabulünün fiili dönüşle mutabakatı | 4 | Üretim–fason–stok şeridi (H yalnız AG-041 ile açılıyor; sahip belirlenmedi) | AG-076 (72 dışında) | — |
| MRK-290 | Banka hareketi kanıt sağlayıcısı | 3 | Kasa/banka şeridi | AG-013 | — |
| MRK-315 | Hazine reddinden tek ters fişe | 3 | C (muhasebe köprüsü) | AG-007 | — |
| MRK-316 | ERP ve Mikro fiş numaraları | 3 | Mikro aktarım şeridi | AG-035 | — |
| MRK-317 | Olaydan fişe ihracat senaryosu | 3 | C (muhasebe köprüsü) | AG-007 | — |
| MRK-323 | Tahsilat onayı rol taslağında eşleşmiyor | 3 | Orkestratör + insan (AG-027) | AG-027 | — |
| MRK-358 | Ters fişte GM eşiği ve vekil | 3 | C (muhasebe köprüsü) | AG-022 | — |
| MRK-399 | Kapanış ve maliyetin WIP tanımları | 4 | Üretim–fason–stok şeridi (H yalnız AG-041 ile açılıyor; sahip belirlenmedi) | AG-069 (72 dışında), AG-156 (72 dışında) | WIP devir yöntemi (oransal/diğer) |
| MRK-409 | K03 masraf kayıt sonrası onayında beş SqlServerFact, finance.txt içind | 3 | Masraf şeridi | AG-024 | — |
| MRK-415 | Olumlu web testi API verisini değiştiriyor. Gerçek okuyucu vade ve tür | 3 | E (Satış) | AG-062 | — |
| MRK-437 | CSV kabulü ekonomik tarihi taşımıyor | 3 | Açılış/mutabakat şeridi | AG-002 | — |
| MRK-438 | Kapanış bir carinin tüm geçmişiyle sınırlı | 3 | Açılış/mutabakat şeridi | AG-025 | — |
| MRK-439 | Normal fişte ek GM onayı | 3 | C (muhasebe köprüsü) | AG-022 | — |
| MRK-440 | DBS ve şirket kartı canlı öncesi boşluğu | 3 | Finans (FX/DBS/kart) şeridi | AG-047 | — |
| MRK-441 | İki ayrı etkinleştirme | 3 | D (test) + Orkestratör/insan (bağlama) | AG-064 | — |
| MRK-443 | Yabancı kimlik geçişi ve belge tarihi | 4 | Platform şeridi (cari kart) — öneri | Ayrı kapsam | — |
| MRK-445 | Kasa girişi ve bekleyen pasifleştirme | 3 | Kasa/banka şeridi | AG-013 | — |
| MRK-446 | Masraf merkezi zorunluluğu | 3 | Masraf şeridi | AG-003 | — |
| MRK-447 | Demirbaşın ilk kayıt zinciri | 3 | Masraf şeridi | AG-028 | — |
| MRK-449 | Sevk sonrası istisna belgesi | 3 | E (Satış) | AG-062 | — |
| MRK-452 | Şirket ortalamasında dışarıdaki öz mal | 4 | Stok/maliyet sahibi belirlenmedi | AG-068 (72 dışında) | Satış marjında dış depodaki öz malın kapsamı (P15: Sinan teyidi) |
| MRK-461 | Mikro dosyası ve fiş numarası mutabakatı | 3 | Mikro aktarım şeridi | AG-035 | — |
| MRK-531 | Halefe devredilmiş kaleme iade, tarihli yaşlandırma yolunu kapatıyor | 4 | Finans dosya sahibi (E koordinasyonu; AG-176 alt işlerine otomatik dahil değil) | AG-176, AG-103 (72 dışında) | — |
| MRK-532 | İade fazlasından oluşan müşteri avansının risk indiriminde kaynağı eks | 4 | Finans dosya sahibi (E koordinasyonu; AG-176 alt işlerine otomatik dahil değil) | AG-176, AG-103 (72 dışında) | — |
| MRK-539 | Toplu açık kalem onayında açılış ayarı sürümünün izlenmemesi | 3 | Açılış/mutabakat şeridi | AG-002 | Toplu açık kalem sürüm kuralı FNS-D86 (P15: Sinan teyidi) |
| MRK-542 | İlk onaylı siparişin sıfır kaynak revizyonu maliyet kabulünü durdurabi | 4 | E (Satış) | AG-060 (72 dışında) | — |
| MRK-543 | İrsaliye sevk miktarı ile ticari kantar payı farklıyken maliyet kanıtı | 4 | E (Satış) | AG-060 (72 dışında) | — |
| MRK-545 | Çok satırlı alış taslağının belirsiz sonucu, form yeniden açılınca kay | 4 | G (Satın alma, 22 Aralık) | AG-073 (72 dışında) | — |

## R7 bağlantı önerilerinin incelemesi
- MRK-067, 225, 452 → AG-068 (72 dışında, doğrulama) + AG-025: AG-025 mutabakat aracıdır; kart maliyeti ve dış depodaki öz mal için kod sahibi yok. MRK-452 kapsamı Sinan teyidi ister.
- MRK-043, 231, 233, 234, 235, 399 → AG-069 (72 dışında, üretim hatları kabul doğrulaması): kod sahibi yok; H oturumu yalnız AG-041 ile açılıyor. Hangi hatların gerçekten kullanıldığı teyit edilmedi.
- MRK-251, 255 → AG-042 (zorunlu, emanet kabul komutu; karar bekliyor) ve AG-076 (72 dışında): emanet tahsisi ve giden fason ayrı izlenir.
- MRK-141, 143, 531, 532 → AG-077, AG-049, AG-176, Finans: AG-176 alt işlerine otomatik eklenmedi; MRK-531/532 Finans dosya sahibi önerisiyle ayrı satır.
- MRK-161, 162, 169, 545 → G ile AG-072/073: kabul ve maliyet (161, 169) ile taslak tekrar güvenliği (545) ayrı kanıt.
- MRK-205, 208: AG-096 araç/sürücü başlığıdır, kapanış dayanağı değildir; kantar farkı politikası ve sabit stok kesiti ayrı karar ve kod.
