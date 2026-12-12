# 06 — Bileşen standartları (Premium Glass)

> **Araştırma/öneri belgesi — karar değildir.** Mevcut bileşenler yeniden yazılmaz; **genişletilir**. "Bugün" sütunu `src/frontend/goymen-erp-web/src/**` taramasına dayanır.

## 1. Ortak durum modeli

Her etkileşimli bileşen yedi görsel durumu tanımlar. Değerler token'dan gelir (`05_TASARIM_SISTEMI.md` §4).

| Durum | Görsel kural | Erişilebilirlik |
|---|---|---|
| Normal | Profilin yüzeyi (cam veya opak) + 1 px kenar | — |
| Hover | Yüzey tonu +%4 / kenar `border-hover`; 80 ms | Yalnız işaretçi; bilgi taşımaz |
| Focus-visible | 2 px vurgu halkası + 2 px boşluk, ≥ 3:1; cam üstünde halka dışına ince opak kontur | `:focus-visible`; asla `outline: none` tek başına |
| Active/pressed | `surface-pressed`, `transform: scale(0.98)` (azaltılmış harekette yok) | `aria-pressed` / `aria-current` / `aria-selected` |
| Disabled | Opaklık değil, renk token'ı (`text-tertiary`, `surface-muted`) — cam üstünde opaklık okunurluğu öldürür | `disabled` veya `aria-disabled` + neden (HelpTip) |
| Loading | İskelet veya satır içi döner gösterge; düzen kayması yok; düğmede metin korunur | `aria-busy`, canlı bölge mesajı |
| Error | `danger` kenar + ikon + metin; alanın altında ilişkili mesaj | `aria-invalid`, `aria-describedby` |

## 2. Bileşen tablosu

| Bileşen | Bugün | Premium Glass hedefi | Cam seviyesi | İş türü |
|---|---|---|---|---|
| **Sidebar** | `AppShell.tsx` 240 px koyu lacivert, simge yalnız grup başlığında, daraltma yok | Sabitken renk tonlu opak (Mica); Spatial profilde önceden bulanıklaştırılmış arka plan üstünde yüzen görünüm (kenardan 12 px, `radius-2xl`); daraltılmış 72 px simge modu (KLN-D124); overlay modunda cam; aktif gösterge yay animasyonu; favoriler (KLN-D128) | L0+ton / overlay'de L2 | Görsel + daraltma (davranış kararı var) |
| **Header / araç çubuğu** | Beyaz şerit; şirket `<select>`, arama, Komutlar, AI | Cam şerit (kaydırılan içerik üstünde gradyan solma, büyük blur yok), şirket seçici combobox, "+ Yeni" (KLN-D124), bildirim, kullanıcı menüsü | L2 | Görsel + "+ Yeni" |
| **Floating dock** | Yok | Yönetici profili ve mobilde alt dock: 4–6 hedef, yetkiye göre; büyütme yalnız işaretçide; ok tuşu gezinmesi | L3 (isteğe bağlı L4 kenar) | Yeni |
| **Navigation / Tabs** | Tabs bileşeni yok (DS-05) | Cam altı çizgili sekmeler, kaydırılabilir; `role="tablist"` | L1 | Yeni (DS-05) |
| **Breadcrumb** | Yok | Kabukta, rota meta verisinden; son öğe `aria-current="page"` | — | Yeni |
| **Command palette** | `shell/commandPalette/*` çalışıyor (yetkili ekranlar, son ekranlar) | Cam modal, gruplu sonuç, kayıt numarasıyla açma (MN-08/MN-11 backend'e bağlı), klavye ipuçları | L3 | Görsel; davranış korunur |
| **Global search** | `search/GlobalSearchBox.tsx` + `/arama` | Palete bağlı tek giriş; sonuç türü rozetleri | L2 | Görsel |
| **KPI card** | Yok (`ExceptionHome` sayı gösteriyor) | Değer + birim + dönem + kaynak + güncelleme zamanı + drill-down; sayaç ilk yüklemede | L1 | Yeni (`goymen-data-intelligence`) |
| **Charts** | Yok | Tek kütüphane, tembel yükleme, token renkleri, tablo alternatifi | L1 kart / L0 çizim alanı | Yeni |
| **Data table** | `ui/DataTable.tsx` (21 kullanım) + 275 yerel `<table>` | Opak yüzey; yapışkan başlık; yoğunluk; sütun seçici; sanallaştırma (1000+ satır); satır hover; seçim ≠ açma | **L0** (kapsayıcı L1) | Genişlet (DS-07) |
| **Forms** | `ui/Field.tsx` (kontrolü biçimlemez) + 718 `<input>`, 321 `<select>` | `TextInput`, `Select`, `Combobox` (async), `NumberInput` (birimli), `DateInput`, `Textarea`, `Checkbox/Radio` (DS-02); alanlar opak | L0 | Yeni (DS-02) |
| **Filters** | "Tüm filtreler" düğmeleri yerel | `FilterBar` + cam çekmece; aktif filtre çipleri; kaydedilmiş görünüm | L1/L2 | Yeni (DS-03) |
| **Dropdown / menu** | Yerel | Popover; cam araç çubuğundan açılıyorsa opak (tek yol kuralı); tip-ahead, ok tuşları | L2 / L0 | Yeni |
| **Modal** | `SwitchConfirmDialog` (odak dönüşü var) | Cam kart + opak içerik; perde opaklaşır; odak tuzağı; Esc | L3 kabuk / L0 içerik | Genişlet |
| **Drawer** | Yok (DS-05) | Sağdan 360–480 px; detay/filtre/AI; odak yönetimi | L2 | Yeni |
| **Notifications / toast** | Yok | Sağ üst cam toast; `role="status"`; eylem sonucu metni ("Yayımlandı") | L2 | Yeni |
| **Tooltip / HelpTip** | `ui/HelpTip.tsx` var | Cam balon, 140 ms, klavye ile açılır, Esc | L2 | Görsel |
| **Date picker** | Yerel `<input type="date">` | Türkçe takvim, klavye ızgarası, `dd.MM.yyyy` | L2 popover | Yeni |
| **Empty state** | `StateBlock` metinleri | İkon + tek cümle + eylem düğmesi (UX-08); "boş ekran eyleme davettir" | L1 | Görsel |
| **Loading state** | `StateBlock` | Bileşen biçiminde iskelet | — | Görsel |
| **Error state** | `StateBlock` (503, 403, çatışma…) | Aynı taksonomi; ikon + açık neden + "Tekrar dene" | L1 | Görsel; metinler korunur |
| **Authentication** | `identity/*` giriş/parola | Ambient arka plan üstünde cam giriş kartı; parola yöneticisi uyumu; hata metinleri korunur | L3 | Görsel |
| **AI Sidebar** | `ai/AiPanel.tsx` 360 px beyaz panel | Cam panel; öneri kartı (amaç, kaynak, güven, etki, gereken yetki, fark); "AI kapalı" durumu | L3 | Görsel (AI canlıda kapalı) |
| **AI Chat** | AI panel içinde | Mesaj balonları, kaynak çipleri, araç çağrısı izi (`ExplainTrace`) | L1 | Görsel |
| **Voice assistant** | Yok | Dinliyor/düşünüyor/konuşuyor durumları, dalga formu, bas-konuş, metin dökümü | L3 | **Karar gerekir** (kişisel veri, mikrofon, sağlayıcı) |
| **Approval card** | İş kutusu listeleri | Kayıt özeti + fark + risk + gerekli yetki + Onayla/Reddet (gerekçe) — karar ekranları ve yetki kapıları aynen | L1 | Görsel |
| **Risk card** | Yok (kredi paneli hesap bazında) | Seviye (metin+ikon+renk), neden, kaynak, sonraki eylem | L1 | Yeni; veri kaynağına bağlı |

## 3. Uygulama sırası (canlı sonrası)

1. **Temel:** token genişletmesi + tema dosyaları + "Cam efekti" tercihi (yalnız kabuk okur).
2. **Kabuk:** Sidebar, Header, Command palette, Modal, Toast, HelpTip, StateBlock görünümü.
3. **Form/tablo çekirdeği:** DS-02 form kontrolleri, DataTable genişletmesi, FilterBar, Drawer, Tabs.
4. **Data Intelligence:** KPI card, chart kartları (yalnız `07`'deki VAR kaynaklarla), Approval/Risk card.
5. **Yönetici ekranı + dock** (Spatial profil).
6. **AI Command Center** (AI etkinleştirme kararından sonra).

Her adım ayrı PR; davranış testleri değişmeden geçmeli, yalnız görsel/sınıf değişir.
