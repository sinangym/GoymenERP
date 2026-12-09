# Design Lab — A2 devir özeti (9 Aralık 2026)

> **Durum: prototip ve ölçüm. Karar değildir.** Dal: `claude/goymen-design-lab-cicb91`, PR açılmadı. Bu yüzden CI
> çalışmaz. ERP koduna, ERP bağımlılıklarına ve `docs/ui/UI_DESIGN_SYSTEM.md`'ye dokunulmadı. Veri sentetik.
> npm paketi yok. Dayanak: Sinan 9 Aralık 2026 (U-2, U-3, U-4); eşleştirme
> `docs/delivery/arastirma/goymen_butunlesik/13_KARAR_ESLESTIRMESI_VE_ASAMA_PLANI.md`.

## Yapılanlar

| U-4 önceliği | Teslim | Dosya |
|---|---|---|
| 1. V25 yönünde Spatial yönetici ekranı | Yeni "Kompozisyon" ekseni (`layout=spatial`). Bulanık sahne üstünde tek pencere, pencere içinde yüzen ikon rayı, alt dock, büyük yarıçap. İç kart/ray/tablo blursuz yarı saydam. Hero: sevk planı halkası, günün sayısı, üç öncelik (kural motoru, AI değil). Kod kopyası yok (U-6) | `css/spatial.css`, `js/screens.js` (`heroHtml`), `js/app.js` |
| 4. Yoğun stok tablosu | Hazır ve kullanıcı kayıtlı görünüm, kolon seçimi, görünür satırların CSV dışa aktarımı (İP-21 yönünde; yalnız tarayıcıda). Spatial'da dock yoğun ekranda gizlenir | `js/screens.js` |
| Tema karşılaştırması | "Üç tema yan yana": aynı ekran üç temada, etkileşimli, aynı ayarla. Cam seviyeleri ekranına spatial etkin opaklık ve kontrast tablosu eklendi | `js/screens.js` (`yanyana`, `spatialContrastCard`) |
| Ölçüm | `tools/measure.js` spatial × tablo × performans × seviye matrisiyle genişletildi. Yeni ekran görüntüleri alındı | `measurements/2026-12-09-a2-*` |

## Ölçüm sonucu (özet; ayrıntı `README.md` "A2 ölçümü")

- **Spatial + canlı blur yoğun tabloda yavaş.** L2'de 16 FPS, klasik kabukta 45 FPS. Ölçüm başsız ve GPU'suz yapıldı; yalnız göreli okunmalı.
- **Ekonomik mod her kompozisyonda ≈60 FPS** veriyor ve spatial görünümü büyük ölçüde koruyor. Bu, görsel kıyasa dayanan bir çıkarımdır; kullanıcı değerlendirmesi yapılmadı.
- **Bordo tema spatial L3'te üçüncül metin kontrastını geçemiyor** (3,70). L2 sınırda geçiyor (4,52).
- **Duman testi:** `pageerror` ve konsol hatası yok. Görünüm kaydetme, kolon gizleme ve CSV (BOM + `;`) çalıştı.

## Doğrulanmayanlar

- Gerçek istemcide (Windows dizüstü, ince istemci/RDP, fabrika terminali) FPS ölçülmedi.
- Kullanıcı değerlendirmesi yapılmadı.
- Ekran okuyucuyla deneme ve axe taraması bu aşamada koşulmadı; A8'de yapılacak.
- Safari/Firefox'ta deneme yapılmadı.

## Çalıştırma

```bash
git switch claude/goymen-design-lab-cicb91
python3 -m http.server 8765          # depo kökünden
# http://localhost:8765/prototypes/goymen-design-lab/index.html?layout=spatial&backdrop=scene#yonetici
node prototypes/goymen-design-lab/tools/measure.js <çıktı-klasörü> --shots
```

## Sıradaki (A8)

- Finans/nakit, Üretim Intelligence, Sipariş girişi, AI Sidebar, AI Command Center ve Mobil ekranlarını ortak bileşenlerle yapmak.
- ECharts ↔ visx karşılaştırması: Lab'a özel `package.json` ile, lisans (`npm view`) ve `npm audit` kaydıyla; `node_modules` ve `dist` depoya girmez.
- Spatial'da "statik yüzeyde canlı blur + önceden bulanık arka plan" karma modunu ölçmek.
- axe ve klavye turu.
