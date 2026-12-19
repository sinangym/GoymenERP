# Mikro Jump — sürüm, örnek fiş ve gerçek döküm listesi

**Doğrulama durumu:** Mikro'nun resmî siteleri (mikro.com.tr, Buluo destek portalı) bu ortamın ağ izninde değil; sayfalar açılamadı. Aşağıdaki menü adları yalnız arama özetlerinden gelir ve "doğrulanmadı" sayılır. Menü adı bulunamayan yerde tahmin yazılmadı.

## 1. Sürüm numarası nasıl öğrenilir
1. Mikro Jump'ı açın. Program içinde sürümü gösteren menü veya ekranın adı kaynaklardan doğrulanamadı. Ekranda sürüm numarasını gördüğünüz yerin (giriş ekranı, başlık çubuğu veya yardım menüsü) fotoğrafını gönderin.
2. Bulamazsanız Mikro bayinize sorun: "Kurulu Mikro Jump sürüm numaramız ve son güncelleme tarihi nedir?"
3. Bilgi için: Mikro'nun sürüm notları sayfasında v17 serisi (17.01 … 17.08c) listeleniyor (arama özeti; sayfa açılamadı).

## 2. Örnek muhasebe fişi nasıl alınır
Tek kaynak eski bir Mikro Jump 15a sürüm notu (sayfa açılamadı):
- Dışa aktarma: "Genel Muhasebe / Muhasebe Fişleri" altında "Muhasebe Fişlerinden Excel Dosyasını Oluşturma" — menü numarası **081018**. Seçilen tarih aralığındaki fişleri evrak detaylarıyla dosyaya yazar.
- İçe aktarma: "Dosyadan Muhasebe Fişi Oluşturma" — menü numarası **081017**.

Adımlar:
1. Mikro Jump'ta menü numarasıyla arama varsa **081018** yazın. Yoksa Genel Muhasebe → Muhasebe Fişleri altında bu adı arayın. Bulamazsanız bayiye "081018 menüsü bizim sürümde hangi adla duruyor?" diye sorun.
2. Test şirketinde veya **gerçek tutar içermeyen** bir günde tek bir fiş seçin. Gerçek fiş kullanılacaksa tutarları ve cari adlarını değiştirip SENTETIK yapın.
3. Excel dosyasını kaydedin. İlk satırdaki kolon başlıkları içe aktarma biçimini gösterir. Biçimi bu dosyadan okuyacağız, tahmin etmeyeceğiz.
4. Dosyayı GitHub'a veya yapay zekâ oturumuna değil, yalnız kolon başlıklarını (ilk satır) ve sentetik tek satırı paylaşın.
5. Aynı şekilde 081017 menüsünün açılış ekranının fotoğrafını gönderin (içe aktarma ayarları).

## 3. Gerçek dökümler — dosyalar, zorunlu kolonlar, tarih
Kararlar: gerçek dökümler **en geç 23 Aralık 2026** (SINAN_KARARLARI_2026-12-06); prova-2 26–27 Aralık; açılış bakiyeleri 31.12.2026 itibarıyla; yükleme 1–3 Ocak. Şablonlar depoda: `docs/operations/veri/acilis_sablonlari/`.

| Dosya | Zorunlu kolonlar (depodaki şablona göre) | Ne zaman |
|---|---|---|
| Mikro hesap planı (S-3 "Hesaplar") | accountCode, accountName | 23 Ara (dosyaya özel tarih tanımlı değil) |
| Hesap eşleme (S-3 "Fatura_Esleme") | mali müşavir listesi + S-3 şablonu | Mali müşavir onayından sonra; prova-2'den önce |
| Cari | sourceSystem, sourceId, partyKind, legalName, roles (+15 isteğe bağlı) | 23 Ara → prova-2 → 1–3 Oca |
| Ürün | sourceSystem, sourceId, legacyCode, name, groupCode | 23 Ara → prova-2 → 1–3 Oca |
| Stok sayımı | sourceSystem, sourceId, locationCode, labelCode, productCode, mikroStockCode, quantityKg, weightBasis | 23 Ara → prova-2; canlıda bağımsız sayım tutanağı |
| Stok maliyeti | locationCode, productLegacyCode, unitCostPerKg | Dosyayla değil, onaylı tek tek giriş |
| Kasa/banka bakiyesi | targetKind, accountCode, currencyCode, amount, asOfDate | Onaylı tek tek giriş |
| Açık alacak / açık borç | sourceSystem, sourceId, partyCode, kalemTuru, documentNumber, documentDate, currencyCode, originalAmount, outstandingAmount (+ dövizlide faturaKuru, tlKarsiligi) | 23 Ara → prova-2 → 1–3 Oca; çek/senetten sonra |
| Çek/senet | sourceSystem, sourceId, direction, instrumentKind, status, serialNumber, partyCode, issuedOrReceivedOn, asOfDate, dueOn, currencyCode, amount | Prova-2; yetişmezse ilk hafta tek tek |
| Banka kredileri | creditAccountCode, currencyCode, principalOutstanding, asOfDate | Canlının ilk haftası elle (YOL-D93) |
| Müşteri kredi limiti | partyCode, calismaSekli, currencyCode, creditLimit | 23 Ara → prova-2 |
| Mikro kaynak toplamları (mutabakat) | company, kind, key, measure, value | Prova-2 ve 1–3 Oca |
| Demirbaş listesi | tanımlı değil | Ocak 2027 |

Gerçek dökümler GitHub'a veya yapay zekâ oturumlarına yüklenmez; yalnız test/canlı sunucuya, sizin yetkilendirdiğiniz kişi tarafından yüklenir.
