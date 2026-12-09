# 11 — Kalan kararlar (kullanıcı / insan kapısı)

> Hiçbiri bu çalışmada kapatılmadı. Her satır somut kullanıcı kararı ister. Önerilen cevap bir **öneridir**.

| # | Soru | Neden gerekli | Öneri [Ön] | Kapı |
|---|---|---|---|---|
| K-1 | Premium Glass görsel yönü ERP için benimsensin mi; hangi profil hangi ekranda? | `UI_DESIGN_SYSTEM.md` satır 8/31 dekoratif stili, ağır gölgeyi, geniş degradeyi reddediyor | Lab L2 + gerçek cihaz/RDP ölçümünden sonra; yoğun tablo/form opak, yönetim/analitik L2–L3 | UI kararı |
| K-2 | Tema başına ölçülmüş opaklık eşiği ve üç performans modu (Kalite/Ekonomik/RDP) kural olsun mu? | %72 evrensel değil (ölçüm: %59–%86) | Evet, tema başına | UI kararı |
| K-3 | Grafik kütüphanesi | prompt1 ECharts/visx, prompt2 Recharts | Lab L2'de ECharts vs bağımlılıksız SVG ölçümü; yeni bağımlılık lisans/sürüm/güvenlik onayıyla | Bağımlılık onayı |
| K-4 | Mobil yönetim ekranı kapsamı | Karar/İP/kod yok | Lab ekran 8 sonrası karar | Kapsam kararı |
| K-5 | FNS-D135 13 haftalık nakit planı canlı sonrasından öne alınsın mı? | Kullanıcı "beklemesin" dedi; karar "canlı sonrası, flag" | Hesap servisi Şubat–Mart 2027'de flag arkasında; OPEN-011 tampon politikası açık kalır | Karar + OPEN-011 |
| K-6 | Müşteri/ürün kârlılığı: DEC-PRDCT-009 ertelemesi daraltılsın mı? | Kullanıcı "beklemesin" dedi | Satır marjından müşteri/ürün brüt marj görünümü (aynı hesaplayıcı); detaylı maliyet dağıtımı ertelemede kalır | Karar |
| K-7 | Dış cari mutabakat (mutabakat mektubu) kapsama alınsın mı? | Kararsız; kanuni zorunluluk bulunamadı | Evet, yapılandırılabilir; sıklık/eşik `OPEN-*` | Karar + MM |
| K-8 | İşletme sermayesi ve yönetim gelir tablosu | Kararsız | DSO/DIO/DPO KPI'ları + mizan→yönetim sınıflaması (MM ile), "resmî değildir" etiketi | Karar + MM |
| K-9 | Settings yasal takvimindeki `BaBsForms` | Ba/Bs Eylül 2024 döneminden itibaren kaldırıldı (yürürlük 1 Ekim 2024) (565 s.n. VUK GT; resmî metin açılamadı) | MM teyidi sonrası katalogdan pasifleştirme (silme değil) — Codex işi | MM + karar |
| K-10 | EK-26 FormulaId'leri ve KPI aktivasyonu | "Aktivasyon yok" | DI-01…DI-05 (06) için FormulaId onayı; aktivasyon flag'li | Formül kararı |
| K-11 | AI-D62 için ağ seçeneği | ERP internete kapalı | Karşılaştırma için C (yalıtılmış test ağı); canlı için B (ayrı AI erişim servisi). ERP dışarıdan erişilebilir olmaz | Ağ/güvenlik politikası |
| K-12 | Anthropic tarafında resmî C# SDK mı, mevcut adaptör mü? | Adaptörde akış/usage/tool_use eksik | AI-D62 sonrası; gateway soyutlaması korunur; yeni NuGet ayrı onay | Bağımlılık onayı |
| K-13 | AiKnowledge uzmanlık notları hangi pakete girsin? | İkinci bilgi tabanı yasak | Release-knowledge'a `uzmanlik` türü veya aynı üretici/onay hattında kardeş paket | Codex ile teknik karar |
| K-14 | Yerel STT/TTS = "kendi model yok" (AI-D63) kapsamında mı? | AI-D63 LLM için | Konuşma motoru LLM değildir; yerelde çalışması AI-D63'ü ihlal etmez (yorum onayı) | Kullanıcı yorumu |
| K-15 | Ses için donanım (16–24 GB GPU) ve ticari TTS (FreyaTTS/Sestek/Azure container) | Lisans ve maliyet | Önce sentetik CPU pilotu; donanım/teklif sonra | Satın alma onayı |
| K-16 | frontend-design skill'inin depoya kopyalanması | `.claude/**` governance | Ayrı PR, iki review | Governance |
| K-17 | Proje düzeyi eklenti etkinleştirme (`enabledPlugins`) | `.claude/settings.json` = Sinan #1189 onayı | Şimdilik gerek yok | Sinan #1189 |
| K-18 | CodeXR satıcısıyla lisans soruları için iletişim | Onaysız iletişim yok | 10 §4 soruları hazır | Kullanıcı onayı |
| K-19 | prompt1 araştırma dosyalarının PR'ı | prompt1 oturumu kendi kullanıcısından onay bekliyor | O oturumda tek onay; ya da bu oturumun dosyaları yüklemelerden geri yüklemesi | Kullanıcı |
| K-20 | Mali müşavir/YMM teyidi | Tüm vergi oranı/eşik/süre/kur türü | 05 §2 tablosu teyide hazır | MM/YMM |
