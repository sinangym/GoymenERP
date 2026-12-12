# 10 — Premium Glass Lab bulguları ve CodeXR değerlendirmesi

> **Durum: ölçüm + ÖNERİ.** Lab: `claude/goymen-design-lab-cicb91` dalında `prototypes/goymen-design-lab/` (izole, sentetik, sıfır bağımlılık). Ölçüm dosyası:
> `prototypes/goymen-design-lab/measurements/2026-12-09-headless-chromium.json`. Üretim koduna Premium Glass uygulanmadı.

## 1. Kullanıcı yönü (9 Aralık 2026) ve Lab'ın karşılığı

| Kullanıcı görüşü | Lab'da |
|---|---|
| Cam yalnız navigasyonla sınırlanmasın | L2–L4'te KPI, grafik, yönetim ve AI kartları yarı saydam; kabuk ve kartlar ayrı opaklık değişkeniyle |
| Opak Enterprise, Soft, Premium, Spatial, kontrollü Liquid karşılaştırılsın | L0–L4 eksen + karşılaştırma ekranı |
| Açık, koyu, bordo temalar | Üç tema |
| Yoğunluk, cam ve animasyon seviyeleri | Sıkı/standart/rahat; animasyon aç/kapa; performans kalite/ekonomik/RDP |
| %72 opaklık, blur katmanı ve efekt alanı evrensel kural değil; ölçümle doğrulansın | Kontrast tarayıcıda hesaplanıyor; kaydırma FPS'i ölçülüyor (aşağıda) |
| Yoğun tablolar ve formlar okunur kalsın | Tablo yüzeyi ayrı eksen (opak/cam); stok tablosu 10.000 satır |
| WebGL ve ileri Liquid Glass yalnız izole deney | Ayrı "Liquid Glass deneyi" sayfası; SVG kırılma yalnız dock/ray; WebGL kurulmadı |

## 2. Ölçümler [Ö]

**Kontrast (en kötü durum alt sınırı, üçüncül/etiket metin, ≥4,5:1):**

| Tema | L0 | L1 | L2 | L3/L4 | Eşik kart opaklığı |
|---|---|---|---|---|---|
| Açık | 5,81 | 5,50 | 4,92 | **4,30** | %73 |
| Koyu | 6,39 | 6,13 | 5,58 | 4,92 | %59 |
| Bordo | 5,66 | 5,15 | **4,22** | **3,29** | %86 |

Ana ve ikincil metin tüm hücrelerde geçer. **Bulgu:** prompt1'deki "metin taşıyan cam ≥ %72 opak" açık temada
neredeyse doğru (%73) ama koyu temada gereğinden katı (%59 yeterli), bordo temada yetersiz (%86 gerekir).
Kural tema başına ölçülen eşik olmalı. Yöntem: yüzey rengi, temanın en açık ve en koyu arka plan ucunun üstüne
karıştırılır; blur ortalamayı yumuşattığı için gerçek kontrast genelde daha iyidir — bu değerler alt sınırdır.

**Kaydırma (10.000 satır, 3 sn programlı kaydırma, başsız Chromium 158, GPU yok — yalnız göreli):**

| Tablo | Performans modu | L0 | L2 | L3 |
|---|---|---|---|---|
| Opak | Kalite | 60 | 56 | 43 |
| Cam | Kalite | 61 | 26 | 23 |
| Opak/Cam | Ekonomik (önceden bulanıklaştırılmış zemin) | 61 | 61 | 60–61 |
| Opak/Cam | RDP (opak, gölgesiz) | 60–61 | 61 | 61 |

Uzun görev: 0. DOM'da en fazla 31 satır (sanal kaydırma).

**Çıkarımlar [Ç]:**
1. Yoğun tabloda en pahalı kalem **canlı `backdrop-filter`**'dır; cam tablo yazılım çizimde FPS'i yarıdan fazla düşürür.
2. "Ekonomik" mod (V25/Fluent Mica'daki gibi önceden bulanıklaştırılmış zemin, canlı blur yok) görünümü büyük ölçüde korur ve tam kare hızını verir — ince istemci/RDP için güçlü aday.
3. Opak tablo + cam kabuk L2'de neredeyse tam hız (56); L3'te kabuktaki büyük blur alanı maliyeti artırır (43).
4. Başsız ölçüm kötü durum yaklaşımıdır; karar için hedef istemcilerde (ofis PC, ince istemci, RDP, tablet) aynı sayfa açılıp üstteki FPS sayacı okunmalı.

## 3. Önerilen kurallar (karar adayı, öneri) [Ön]

- Tema başına ölçülmüş eşik opaklık; bordo temada içerik yüzeyi ≥ %86 veya üçüncül metin tonu koyulaştırılır.
- Yoğun tablo ve form alanları varsayılan **opak** yüzey; cam tablo kullanıcı tercihi olarak yalnız GPU'lu istemcide.
- Üç performans modu ürün ayarı olarak: Kalite / Ekonomik / RDP; RDP otomatik algılanamazsa kullanıcı seçer.
- L4 SVG kırılma yalnız dekoratif öğede (dock/ray), metin üstünde değil, yalnız Chromium; üretimde varsayılan kapalı.
- Bu kurallar `UI_DESIGN_SYSTEM.md` satır 8/31 ile çelişir → yeni UI kararı gerekir.

## 4. CodeXR

- **Satın alma yok** (kullanıcı talimatı). Lab'da CodeXR veya başka ücretli kaynaktan kod yok; V25/V30/V58/V60/V63/V64/Friday yalnız ilke düzeyinde referans (katmanlı derinlik, mekânsal pencere, dock, durum orb'u, önceden bulanıklaştırılmış zemin).
- **Source Code 2.0'ın gerçek değeri [Ç]:** Lab, ihtiyaç duyulan görsel dilin bağımlılıksız CSS/SVG ile üretilebildiğini gösterdi. Satın almanın kalan olası değeri: hazır animasyon/ikon setleri ve zaman kazancı — Lab L2 sonunda yeniden değerlendirilir.
- **Satıcıya sorulacak lisans soruları (onaysız iletişim yok):**
  1. Kaynak kod, ticari, kapalı devre, şirket içi (on-prem) bir ERP'nin parçası olarak kullanılabilir mi? Kullanıcı/kurulum sınırı var mı?
  2. Türetilmiş eserin (değiştirilmiş bileşen) mülkiyeti ve yeniden dağıtım hakkı (müşteri kurulumuna dağıtım dahil)?
  3. Paket içindeki üçüncü taraf varlıklar (font, ikon, görsel, ses) ayrı lisanslı mı; listesi ve lisans metinleri?
  4. Güncelleme ve güvenlik düzeltmesi süresi; destek bitince kullanım hakkı sürer mi?
  5. Lisans süreli mi, kalıcı mı; fatura ve vergi belgesi Türkiye'de geçerli biçimde verilir mi?
  6. Yapay zekâ ile üretilmiş içerik var mı; varsa hak durumu?
  7. Kaynakta dış ağ çağrısı, telemetri veya lisans doğrulama sunucusu var mı (internete kapalı ERP için kritik)?
