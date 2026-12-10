# 03 — Anthropic Finance eklentisi: analiz ve Türkiye uyarlaması (9 Aralık 2026)

> Ajan araştırma çıktısıdır; **karar değildir**. Kurulum yapılmadı, üçüncü taraf kodu çalıştırılmadı; dosyalar
> raw.githubusercontent.com'dan düz metin olarak okundu.
> **[D]** Doğrulanmış (kaynakta okundu) · **[Ç]** Çıkarım · **[Ö]** Öneri.

## 1. Kimlik

| Alan | Değer | Tür |
|---|---|---|
| Depo | https://github.com/anthropics/knowledge-work-plugins/tree/main/finance | [D] |
| Geliştirici | Anthropic (resmî) | [D] |
| Okunan commit | `ac1fedc80c3113d3e2dee55b7c5a17ff887d0c25` (2026-12-08T22:43Z, depo HEAD) | [D] |
| Eklenti sürümü | `plugin.json` → `finance` **1.3.0**; klasörde son değişiklik 21 Eyl 2026 (`c71b6f3`) | [D] |
| Lisans | **Apache-2.0** (kök `LICENSE` ve `finance/LICENSE`) — ticari kullanım, değiştirme, fork serbest; NOTICE/değişiklik bildirimi (Apache §4) | [D] |
| Ürün sayfası | https://claude.com/plugins/finance (Cowork için "Install in Cowork" bağlantısı) | [D] |
| Hedef yüzey | "Built for Claude Cowork, also compatible with Claude Code" (kök README) | [D] |

**Kurulum komutları güncel mi?** Evet [D] — README ve code.claude.com dokümanıyla uyumlu:

```
claude plugin marketplace add anthropics/knowledge-work-plugins
claude plugin install finance@knowledge-work-plugins
```

Oturum içinde `/plugin marketplace add …` / `/plugin install …`; proje kapsamı için `--scope project`
(`.claude/settings.json` → `enabledPlugins`). Bu marketplace'te otomatik güncelleme **varsayılan kapalı**.
Kaynak: https://code.claude.com/docs/en/discover-plugins. **Bu oturumda kurulum yapılmadı** (izin yok, istem §24).

## 2. Gerçek içerik envanteri [D]

Klasör: `.claude-plugin/plugin.json`, `.mcp.json`, `CONNECTORS.md`, `LICENSE`, `README.md`, `skills/<8>/SKILL.md`.
**`commands/`, `scripts/`, `agents/`, `hooks/`, `references/` yok.** Komutlar 13 Mart 2026'da skill'e taşındı
(commit `2d6f7e2` "Migrate commands to skills across all plugins"); README ve claude.com sayfası hâlâ "Commands" tablosu
gösteriyor.

| İstenen ad | Gerçek | Çağrı | İçerik türü | Veri bağlantısı | ABD varsayımı |
|---|---|---|---|---|---|
| journal-entry-prep | Var, `user-invocable: false` (186 satır) | Model arka planda yükler | Metodoloji + kontrol listesi: tahakkuk türleri, amortisman yöntemleri, onay matrisi, 9 yaygın hata | Yok | Hafif (ASC 606 dili, ABD bordro) |
| /journal-entry | Skill `journal-entry` (131 satır) | `/finance:journal-entry <tür> [dönem]` (gövdede yanlışlıkla `/je`) | 5 adımlı iş akışı: veriyi `~~erp`/`~~data warehouse`'tan çek → türe göre **model hesaplar** → Markdown fiş şablonu → 11 maddelik kontrol → çıktı | `~~erp`, `~~data warehouse` | Orta |
| reconciliation / /reconciliation | Tek skill `reconciliation` (175 satır) | `/finance:reconciliation <hesap> [dönem]` | GL↔alt defter, banka, şirketler arası mutabakat metodolojisi; kalem kategorileri (zamanlama/düzeltme/inceleme), yaşlandırma biçimi, eskalasyon eşikleri (>$10K, >$50K, >60/90 gün) | **Yok** (connector çağırmıyor) | Eşikler USD "örnek" |
| financial-statements | Var (335 satır) | `/finance:financial-statements <sıklık> <dönem>` | Gelir tablosu/bilanço/nakit akış şablonları, varyans formülleri, önemlilik eşikleri, US GAAP sunum (ASC 220/210/230, IAS karşılıkları), dönem sonu düzeltmeleri | `~~erp`, `~~data warehouse` | **Evet** (US GAAP öncelikli) |
| /income-statement | **Dosya yok**; işlevi `financial-statements` karşılar | — | — | — | — |
| variance-analysis | Var (266 satır) | `/finance:variance-analysis <kalem> <dönem> vs <karşılaştırma>` | Fiyat/miktar, oran/karma, kadro, harcama kategorisi ayrıştırma formülleri; eşik çerçevesi; anlatı yapısı; metin şelale | Yok | Örnek USD; yöntem evrensel |
| close-management | Var, `user-invocable: false` (221 satır) | Arka planda | Ay sonu takvimi (T+1…T+5), bağımlılık haritası, kritik yol, 3/5 günlük kapanış | Yok | Hafif |
| audit-support | Var, `user-invocable: false` (374 satır) | Arka planda | SOX 404 kontrol testi metodolojisi, örneklem, workpaper, eksiklik sınıflandırması, ITGC | Yok | **Tamamen SOX/PCAOB** |
| /sox-testing | Skill `sox-testing` (218 satır) | `/finance:sox-testing <kontrol alanı> [dönem]` (gövdede `/sox`) | Kontrol matrisi, örneklem tablosu, workpaper şablonu; **rastgele seçim modele bırakılmış, RNG kodu yok** | Popülasyon kullanıcıdan | **Evet** |

**Sayılar:** 8 skill (5 çağrılabilir + 3 arka plan), **0 komut dosyası, 0 satır hesaplama kodu**. Kök README:
"markdown and JSON, no code, no infrastructure, no build steps". [D]

**`.mcp.json`:** snowflake (URL boş), databricks (URL boş), bigquery, slack, google calendar (URL boş), gmail (URL boş).
**ERP sunucusu yok.** CONNECTORS.md'de `~~erp` satırı: "no supported MCP servers yet" (NetSuite, SAP, QuickBooks, Xero
önerilir). [D]

**Connector soyutlaması:** "`~~category` as a placeholder for whatever tool the user connects in that category … any MCP
server in that category works." Skill gövdelerinde fiilen kullanılan yer tutucular yalnız `~~erp` ve `~~data warehouse`
(journal-entry, financial-statements). Diğer 6 skill saf metodoloji. [D]

## 3. Hangi parça hazır? (istem §5)

| Parça | Finance eklentisinde var mı | Not |
|---|---|---|
| Prompt | **Evet** | Bütün değer burada |
| İş akışı | **Evet** (metin) | Adım listeleri |
| Hesaplama kodu | **Hayır** | Tahakkuk, amortisman, varyans, örneklem büyüklüğü **LLM'e yaptırılıyor** |
| Veri bağlantısı / connector / MCP | **Yalnız yer tutucu** | ERP MCP sunucusu yok |
| Rapor şablonu | **Evet** (Markdown) | Fiş, gelir tablosu, mutabakat, şelale |
| Kontrol listesi | **Evet** | Kapanış, fiş kontrolü, SOX |
| Kullanıcı arayüzü | **Hayır** | Claude Code/Cowork sohbeti |
| Onay mekanizması | **Hayır** | Yalnız metinde "onay al" telkini |

**Sonuç [Ç]:** Finance eklentisi **tamamlanmış muhasebe yazılımı değildir**; deneyimli bir kontrolörün metodoloji notları
ve şablonlarıdır. GöymenERP'nin mimari değişmezi "Formula/UI/report aynı deterministic backend calculator'ı kullanır"
ve "Fiyat/formül/toleransı ekran içinde yeniden yazma" yasağıyla, hesaplama adımları **olduğu gibi canlıya alınamaz**.

## 4. Neler yeniden kullanılabilir? (soru 5)

| Parça | Sınıf (bkz. 05) | Nasıl kullanılır | Ne değişmeli |
|---|---|---|---|
| reconciliation metodolojisi | **C** | Banka/cari mutabakat **öneri metni** ve "eşleşmeyen kalem açıklaması" için prompt şablonu; kalem kategorileri (zamanlama/düzeltme/inceleme) Finans ekstre eşleştirmesinin AI açıklamasına uyar | USD eşikleri → TL ve Settings'ten yapılandırılabilir (AGENTS.md "hard-coded tolerance kullanma"); eşleştirme deterministik kalır (FNS-D130/131) |
| variance-analysis teknikleri | **C** | Fiyat/miktar/karma/kur/fire ayrıştırma **formüllerinin spesifikasyon kaynağı**; formül backend calculator'a yazılır, golden test ile kilitlenir; AI yalnız anlatı üretir | Formüller ChatGPT/Sinan golden sürecinden geçmeli (formül = K3) |
| close-management takvimi | **C** | Dönem kapanış kontrol listesi taslağı; Work modülünde görev şablonu olarak | Türkiye adımları eklenmeli (§5); Mikro ilk yıl resmî defter (YOL-D3) |
| journal-entry-prep hata listesi | **D** | Fiş taslağı incelemesinde "dikkat edilecekler" bilgi kartı | TDHP, VUK, KDV/tevkifat (KLN-D12: 391 = KDV − tevkifat) |
| financial-statements şablonları | **D** | Yönetim raporu biçim referansı | US GAAP → TMS/TFRS veya BOBİ FRS sunumu; resmî tablo Mikro'da |
| journal-entry iş akışı | **D** | Mevcut "sistem fiş taslağı üretir, muhasebeci onaylar" (KLN-D10) zaten daha güçlü; yalnız açıklama dili referansı | LLM fiş hesaplamaz |
| audit-support / sox-testing | **D/E** | İç kontrol ve örneklem **rehberi** olarak okunabilir | SOX'un Türkiye'de yasal karşılığı yok; canlı ERP'de kullanılmamalı. Örneklem gerekiyorsa deterministik RNG + audit |
| CONNECTORS.md `~~erp` düzeni | **B** | Claude Code/Cowork'te geliştirici/analist kullanımı için bir GöymenERP MCP sunucusu ileride bağlanabilir | Yalnız salt okunur, şemalı, CompanyId filtreli araçlar (bkz. 06) |

**Doğrudan kullanılabilir (A) parça yoktur** — Türkçe/Türkiye bağlamı ve deterministik hesap kuralı nedeniyle. [Ç]

**Geliştirme ortamında kullanım [Ö]:** Eklenti, Claude Code'a kişisel kapsamda (`--scope user`) kurularak muhasebe/finans
ekibinin **sentetik veya kendi yapıştırdığı anonim veriyle** metodoloji asistanı olarak denenebilir. Bu, canlı GöymenERP
özelliği **değildir**; şirket verisi buraya yapıştırılırsa AI-D64 ve OPEN-020 kuralları ihlal edilir.

## 5. Türkiye'ye uyarlanması gereken alanlar (soru 15)

Bu tablo hukuki görüş değildir; mevzuat maddeleri mali müşavir/YMM teyidi gerektirir (**M**).

| Alan | Eklentideki karşılık | Türkiye gereksinimi | GöymenERP'de mevcut durum |
|---|---|---|---|
| Hesap planı | Serbest "account code" | **Tekdüzen Hesap Planı** (MSUGT); 120/320/391/191 vb. | FNS-D140: üç şirket aynı TDHP ana planı + şirket alt hesapları; KIM-D72/D92 cari 120/320 kodları |
| Yevmiye/fiş | Auto-reverse tahakkuk | VUK defter-belge düzeni, yevmiye madde numarası, e-Defter berat | Fiş taslağı + muhasebeci onayı (KLN-D10); resmî defter **Mikro'da** (YOL-D3) |
| KDV | Yok | Çoklu oran, istisna (ihracat, ihraç kayıtlı — SAT-D73), indirim/iade | KLN-D13 çoklu oran; Settings tax-master |
| Tevkifat | Yok | KDV tevkifatı (demir-çelik dahil kısmi tevkifat oranları — **M**) | KLN-D12: 391 = KDV − tevkifat |
| Stopaj | ABD bordro vergisi | GV stopajı (serbest meslek, kira vb.) | Bordro ertelendi (ERTELENEN_KAPSAM) |
| Kur farkı | "FX revaluation" | VUK 280 değerleme, gerçekleşen/gerçekleşmeyen kur farkı, TCMB kuru | FNS-D158–D164: ERP hesaplar, resmî kur farkı fişi Mikro'da; SAT-D54/55 kur günü |
| e-Fatura/e-Arşiv/e-İrsaliye | Yok | GİB e-Belge, entegratör | İlk gün Mikro entegratörü (YOL-D96); ERP'den ilk belge e-İrsaliye (canlı sonrası) |
| e-Defter | Yok | Aylık berat, saklama | Mikro (YOL-D3) |
| Ba/Bs | Yok | 5.000 TL üstü formlar (**M**: güncel had teyit) | Mikro; Settings yasal takvim kataloğunda var |
| Finansal raporlama çerçevesi | US GAAP / IAS | **TMS/TFRS** (bağımsız denetime tabi ise) veya **BOBİ FRS**; vergi tabanlı tablolar (**M**: şirketin tabi olduğu çerçeve teyit) | Resmî tablolar Mikro; ERP yönetim raporu |
| İç kontrol | SOX 404 | Yasal SOX yok; TTK denetim, şirket içi kontrol; görev ayrılığı | SoD (maker≠checker) sahip serviste |
| Kapanış adımları | 5 günlük ABD kapanışı | KDV beyannamesi (ayın 28'i — **M**), muhtasar, e-Defter beratı, Ba/Bs, kur değerlemesi, amortisman, karşılıklar | Settings `legal-deadline-calendar` |
| Mutabakat | Banka/GL/IC | Banka + **cari mutabakat mektubu** (TTK uygulaması) + şirketler arası | Banka eşleştirme ve IC mutabakat var; cari mutabakat mektubu **yok** |

**Yabancı GAAP/SOX kuralları doğrudan uygulanmaz** (istem §6). Bu uyarlama, eklentinin forklanıp `goymen-finance-ai`
iç Skill'i olarak yeniden yazılmasıyla yapılabilir (bkz. `12_YOL_HARITASI_VE_ILK_PAKET.md` §5); canlı ERP özelliği
ise ayrıca backend servisi + araç + UI gerektirir.

## 6. AI-D64 etkisi (kritik) [Ç]

AI-D64: "Kişi adı ya da para tutarı geçen içerik buluta hiç gitmez." Finance eklentisinin her iş akışı tutarlarla
çalışır. Bu nedenle canlı GöymenERP'de bulut Claude ile finans analizi **ancak şu desenle** mümkündür:

1. Kullanıcının sorusu (tutar/kişi adı içermiyorsa) buluta gider; model **yalnız araç çağrısı planlar** (mevcut
   `PlanAsync` tasarımı zaten böyle).
2. ERP aracı tutarları **sunucuda** hesaplar; cevap **deterministik şablonla** sunucuda oluşturulur
   (`AiGroundingValidator` sayıları zaten araç sonucundan ister).
3. Tutar içeren araç sonucu modele **geri gönderilmez**; model yalnız yapı/etiket/durum gibi tutarsız özet görür.

Bunun "maskelenmiş tutar" (ör. `{{TUTAR_1}}`) ile modele geri verilmesinin AI-D64 kapsamında izinli olup olmadığı
**karar değildir** → `NEEDS-SINAN` adayı (bkz. `12_...md` §7). Varyans anlatısı, nakit yorumu gibi "tutarı yorumlayan"
özellikler, şirket içi model (AI-D63, OPEN-014) veya ayrı karar olmadan buluta gidemez.
