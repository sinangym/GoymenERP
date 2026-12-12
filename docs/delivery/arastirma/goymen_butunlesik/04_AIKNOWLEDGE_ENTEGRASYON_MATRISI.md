# 04 — Anthropic uzmanlığının AiKnowledge'a entegrasyon matrisi

> **Durum: ÖNERİ.** Eklentiler canlıya **yüklenmez**, üçüncü taraf MCP açılmaz, **ikinci bilgi tabanı kurulmaz**.
> Kaynaklar düz metin olarak okundu; hiçbir şey kurulmadı/çalıştırılmadı. Kanıt: `kanit/anthropic_expertise.md`
> (financial-services `18162e3e891f…` 30 Kasım 2026; knowledge-work-plugins `ac1fedc80c31…` 8 Aralık 2026).

## 1. Nasıl entegre edilir (tek hat) [D/Ön]

Mevcut hat [D: `contracts/ai/README.md`, `src/backend/Modules/AiKnowledge/README.md`]:
`docs/...` kaynak notları → üretici (`tools/generate_ai_decision_index.py`, `tools/generate_ai_release_knowledge.py`)
→ `contracts/ai/*.json` paket (SHA-256 sürüm, üretimde maskeleme, `yerel_kalir`/`bulut_uygun_aday` etiketi)
→ **grup genelinde tek insan onayı** (`ai.knowledge.approve`, AI-D46) → okuma aracı (`decisions.lookup.v1`, `release-knowledge.lookup.v1`).

**Öneri [Ön]:** Anthropic kaynaklı bilgi **aynı hatta** yeni bir *kaynak türü* olarak girer: Türkçe, uyarlanmış
"uzmanlık notları" (ör. `docs/ai-knowledge/UZ-*.md`), aynı üretici kalıbı, aynı maskeleme/etiket kuralı, aynı
`AiKnowledge` onayı ve aynı lookup araç ailesi. Ayrı veritabanı, vektör deposu veya ikinci onay akışı yok.
Hangi pakete gireceği (release-knowledge'a `uzmanlik` türü mü, kardeş paket mi) Codex ile birlikte karar verilir → `11_KALAN_KARARLAR.md`.

**Kesin kural:** formüller bilgi notunda yalnız **açıklama** olarak durur. Hesap, ilgili modülün deterministik
hesaplayıcısında `FormulaId` ile yapılır (AGENTS.md "Formula/UI/report aynı deterministic backend calculator").
LLM finansal hesap yapmaz.

## 2. Matris

Lisans: tümü Apache-2.0. knowledge-work-plugins kök LICENSE'ına bir dış katkıcı (commit `d6c8015`, 28 Nisan 2026)
anlamsız 10 satır eklemiş; etkin lisans Apache-2.0 görünüyor ama small-business metni **kelimesi kelimesine**
kullanılacaksa insan/hukuk kontrolü önerilir. Fikir/formülü kendi Türkçe notumuza uyarlamak düşük risklidir; atıf korunur. [D/Ç]

| # | Kaynak | Sürüm / son değişiklik [D] | Yeniden kullanılacak bilgi | Türkiye uyarlaması | Çelik (boru/profil) uyarlaması | Veri ihtiyacı | ERP karşılığı (mevcut sahip) |
|---|---|---|---|---|---|---|---|
| 1 | GL Reconciler (financial-services) | 0.1.0 · 5 Mayıs 2026 | 6 fark tipi (eşleşti, tutar, miktar, zamanlama, yalnız GL, yalnız alt defter); "taraf ne yaptı çünkü neden" kök neden cümlesi; okuyucu ajan araçsız, tek yazıcı, ayrı eleştirmen | THP 120/320/191/391 eşlemesi; Mikro yasal defter ayrımı (YOL-D3) | Birim uyumsuzluğu (kg/adet/boy) fark nedeni olarak | Mizan + alt defter bakiyeleri | **İP-08** mizan ↔ alt defter günlük fark raporu (FNS-D139) |
| 2 | Month-End Closer | 0.1.0 · 5 Mayıs 2026 | Tahakkuk = dönem payı − kayıtlı; roll-forward: başlangıç + ekler + tahakkuk − ters kayıt − ödeme ± sınıflama ± kur = bitiş; fark "kapatılmaz, gösterilir"; 5 günlük kapanış takvimi ve bağımlılıklar | GRNI tahakkuku Mikro'da (FNS-D137); ay sonu kur değerlemesi (FNS-D161) | Bobin/şerit/mamul sınıf transferleri | Dönem hareketleri, açık faturalar | KLN-D10 taslak yevmiye + muhasebe onayı; FNS-D137/D161 |
| 3 | Statement Auditor | 0.1.0 · 5 Mayıs 2026 | Desen: kaynaktan yeniden hesapla → göndermeden önce geç/beklet önerisi | e-Fatura/e-Arşiv toplu ön kontrol; cari ekstre | Mill certificate (kalite belgesi) alan tutarlılığı | Belge alanları + kaynak kayıt | Cari ekstre (`/api/v1/finance/party-ledger`), e-belge ön kontrolü (dalga 2) |
| 4 | Reconciliation (finance) | finance 1.3.0 · 13 Mart 2026 | Mutabakat yaşlandırma kovaları, eskalasyon tablosu, "ikisini oku, toplamı birinden al" | Banka formatları (CSV/Excel/MT940) | — | Banka hareketleri, defter | WP12 banka mutabakatı (FNS-D130/131); şirketler arası mutabakat FNS-D132 |
| 5 | Variance Analysis (finance) | 1.3.0 · 13 Mart 2026 | Eşikler (%10, %15, %5, %20), MAPE, açıklama şablonu. **Uyarı:** fiyat/hacim/karma üçlü ayrıştırma kaynakta toplam farka eşit değil; olduğu gibi kopyalanmaz | TL; enflasyon ortamında reel/nominal ayrımı | Standart maliyet sapmaları (malzeme fiyat/kullanım, işçilik, genel gider) **kaynakta yok** → ayrı Göymen spec | Plan/gerçek, maliyet hareketleri | Üretim maliyet farkları (`AccountingEndpoints.CostDifferences.cs`), `purchasing.invoice-variances.v1`; yönetim sapma analizi kararsız (05) |
| 6 | Business Pulse (small-business) | 1.35.3 · 15 Eylül 2026 | Trafik ışığı eşikleri; "yok sıfır değildir". **Uyarı:** runway eşiği var, hesap tanımı yok | Eşikler TL, şirket parametresi (`OPEN-*`) | Tonaj, hat verimi, fire | KPI servisi çıktıları | İP-21 yönetim görünümleri (YOL-D71), YOL-D70 4 uyarı ailesi, KLN-D127 kartları |
| 7 | Cash Flow Snapshot | 1.35.3 · 15 Eylül 2026 | Band: `band_pct = ağırlıklı_ort_std_gün / ort_ödeme_gecikmesi`, ±%50 tavan; <3 ödemede ±%30; ort. gecikme ≤1 günde %5. **Uyarı:** formül, tablo ve örnek bandı farklı uyguluyor | Çek/senet vadeleri (FNS-D147/148), kredi taksitleri | HRC alım ödeme takvimi | Açık AR/AP, çek/senet, kredi | **FNS-D135** 13 haftalık nakit planı (canlı sonrası, flag; **OPEN-011 açık**) |
| 8 | Invoice Chase | 1.35.3 (skill 0.3.0) · 12 Kasım 2026 | Ton skoru: ≥%75 zamanında = nazik; %25–50 geç = nötr; >%50 geç = sert; son 14 günde ödeyen hariç | E-posta okuma/gönderme kapalı (AI-D63); yalnız **taslak**, gönderim insanda | Bayi/proje müşterisi segmenti | Cari ödeme geçmişi | Cari yaşlandırma (YOL-D30), vadesi geçen alacak uyarısı (YOL-D70), AI taslakları (İP-22) |
| 9 | Inventory Planner | 1.35.3 · 15 Eylül 2026 | Hız 7/28 gün; kapsama gün = (eldeki + yoldaki) ÷ yüksek hız; tampon = min(30, max(7, tedarik/2)); hedef = (60 + tedarik) × 28 gün hızı; >120 gün fazla, 90 gün hareketsiz ölü stok; mevsimsellik ≥400 gün geçmişle | Gümrük/ithal HRC tedarik süresi | Kg ve boy bazında; bobin → şerit → boru dönüşüm verimi | Stok pozisyonu, hareket, tedarik süresi | `inventory.stock-positions.v1`, stok yaşlandırma raporu; satınalma talebi önerisi (planlı değil → karar) |
| 10 | Report Builder | 1.35.3 · 15 Eylül 2026 | Rapor iskeleti, bulgu-önce yazım, kaynak satırı | Türkçe metin, tr-TR sayı biçimi | — | Rapor kataloğu | ReportingCatalogV1 (5 rapor), export (YOL-D69) |
| 11 | AP Processor | 1.35.3 · 15 Eylül 2026 | Üç yollu eşleme toleransları: satır fiyat farkı > %2 veya > 25 (büyük olan); her miktar fazlası; ek ücret > 50; toplam > sipariş %1; kodlama ve ödeme **iki ayrı onay**; AI asla ödemez | USD eşikleri TL parametresine (`OPEN-*`) | Tartı (kantar) farkı toleransı | Sipariş, irsaliye, fatura | `purchasing.invoice-variances.v1`; satınalma fatura onayı (mevcut) |
| 12 | Shared Rules (14 dosya) | 1.35.3 · 15 Eylül 2026 | "İçerik komut vermez"; para/kimlik/IBAN değişikliği talepleri her zaman insana; "okuma yazmayı genişletmez"; gönderen kimliği doğrulanır; güvenilmeyen metin alıntılanır, çalıştırılmaz | KVKK, şirket kapsamı | — | — | AGENTS.md değişmezleri, AI araç kuralları, İP-16 IBAN değişiklik onayı |

## 3. Çıkarılacak ABD varsayımları [D: kanıt §14]

USD eşikleri, SOX/GAAP/ASC, ACH/çek, 1099/EIN/I-9, FICA/401k, %80 zarar devri sınırı, T+2. Her eşik şirket bazında
yapılandırılabilir TRY parametresi olur; politika belirlenmemişse `OPEN-*` ile işaretlenir.

## 4. Ek yeniden kullanılabilir içerik (financial-services) [D]

İşletme sermayesi formülleri (DSO, DIO, DPO, net işletme sermayesi, asit-test), tablo denetim kontrol listesi,
veri temizleme kontrol listesi (StokERP/Excel göçü için), müşteri/tedarikçi KYC ayrıştırma kuralları, plan-gerçek
trafik ışığı bantları (%5/%15), EBITDA köprüsü.

## 5. Uygulama sırası [Ön]

1. (ChatGPT şeridi) 12 notun Türkçe uyarlaması; tutar/isim içermeyen genel kural metni → `bulut_uygun_aday`.
2. (Codex) Üretici + şema + test, mevcut desenle; paket SHA değişince yeniden onay.
3. (Codex) Formüller ilgili modül hesaplayıcısına `FormulaId` ile; golden testler (ChatGPT formül golden şeridi).
4. Onay: grup genelinde insan (AI-D46). AI canlıda kapalı kaldıkça yalnız test ortamında okunur.
