# 17 — AiKnowledge uzmanlık kataloğu: Finance, Small Business, Financial Services (9 Aralık 2026)

> **Durum: ARAŞTIRMA ve ÖNERİ. Karar değildir, karar siciline işlenmez.** Bu dosya `13_KARAR_ESLESTIRMESI_VE_ASAMA_PLANI.md`
> içindeki **A5** aşamasının çıktısıdır. Hiçbir repo dosyası, canlı AiKnowledge verisi, paket, onay veya araç değiştirilmedi.
> Hiçbir eklenti kurulmadı, üçüncü taraf kod çalıştırılmadı, GitHub'a bir şey yazılmadı.
>
> **Numara notu [D]:** Görevde "D-10" olarak geçen kullanıcı yönlendirmesi, `13_...md` satır 41'de **U-10** ("Anthropic uzmanlığının
> yeniden kullanımı") olarak kayıtlıdır. Raporun kendi **D-10**'u (12 §11) AI Lab konusudur. Numara çakışması `13_...md` satır 46'da
> yazılıdır. Bu katalog U-10'a karşılık gelir. Bağlı rapor kararı **D-18**, açık soru **K-13**'tür.
>
> **Etiketler:** **[D]** doğrulandı (kaynak, komut veya URL verilir) · **[Ç]** çıkarım · **[Ön]** öneri · **doğrulanmadı** = kontrol edilemedi.
>
> **Değişmez kurallar (bütün maddeler için geçerli):**
> 1. **LLM finansal hesap yapmaz.** Her sayı, sahibi olan modülün deterministik backend hesaplayıcısından veya şemalı okuma aracından
>    gelir (AGENTS.md "Formula/UI/report aynı deterministic backend calculator'ı kullanır"). Bilgi notunda formül yalnız
>    **açıklama** olarak durur.
> 2. **Paralel bilgi tabanı kurulmaz.** Her şey mevcut hatta girer: kaynak not → üretici → `contracts/ai/*.json` → grup onayı
>    (AI-D46) → okuma aracı (§2).
> 3. **AI-D64:** Kişi adı veya para tutarı geçen içerik buluta hiç gitmez. Bu nedenle uzmanlık notlarında **somut tutar yazılmaz**.
>    Eşikler "Ayarlar'daki şirket parametresi" diye anılır (§2.5).
> 4. **YOL-D3 / DEC-INT-001:** İlk yıl resmî muhasebe, e-Defter ve e-belge Mikro'da kalır. Buna bağlı maddeler **[MİKRO]** ile işaretlidir.
> 5. Mevzuat satırları resmî sitelerden doğrulanamadı (resmigazete.gov.tr, gib.gov.tr ve mevzuat.gov.tr bu ağdan açılmıyor; bkz.
>    `05_YONETIM_FINANSI_VE_MEVZUAT.md` §2). Bu nedenle **"YMM teyidi gerekir"** diye işaretlidir.

---

## 1. Kaynaklar, sürümler, lisanslar

### 1.1 Depolar [D]

| Kısa ad | Depo | Okunan commit | Tarih | Doğrulama |
|---|---|---|---|---|
| **KWP** | `anthropics/knowledge-work-plugins` | `ac1fedc80c3113d3e2dee55b7c5a17ff887d0c25` | 2026-12-08 | `git ls-remote https://github.com/anthropics/knowledge-work-plugins HEAD` bugün aynı SHA'yı verdi; yerel salt-okuma klonu temiz (`git status` boş) |
| **FS** | `anthropics/financial-services` | `18162e3e891fc005e5e44523e392e73a1a202da8` | 2026-11-30 | `git ls-remote` bugün aynı SHA; yerel salt-okuma klonu temiz |
| FS (eski ad) | `anthropics/financial-services-plugins` | aynı SHA (`18162e3e…`) | — | `git ls-remote` aynı HEAD'i verdi. Depo yeniden adlandırılmış/yönlendirilmiş [Ç] |
| — | `anthropics/claude-for-financial-services` | — | — | `git ls-remote` kimlik istedi (public değil ya da yok). **doğrulanmadı**, kullanılmadı |

`gh api` bu depolar için önceki oturumda 403 verdi (`kanit/anthropic_expertise.md` §0). Bu oturumda düz `git` yeterli oldu.

### 1.2 Kullanılan klasörler ve sürümler [D]

| Kaynak | Yol | Sürüm | İçerik türü |
|---|---|---|---|
| KWP finance | `finance/skills/{reconciliation, variance-analysis, close-management, journal-entry-prep, journal-entry, financial-statements, audit-support, sox-testing}/SKILL.md` | `finance/.claude-plugin/plugin.json` → 1.3.0 | Yalnız Markdown, hesap kodu yok |
| KWP small-business | `small-business/skills/{business-pulse, cash-flow-snapshot, invoice-chase, inventory-planner, report-builder, ap-processor, month-end-prep, close-month, monday-brief, …}` + `small-business/shared/*.md` (14 kural dosyası) | `plugin.json` → 1.35.3 (son değişiklik `ab9dd48`, 2026-11-30) | Yalnız Markdown (44 skill) |
| FS fund-admin | `plugins/vertical-plugins/fund-admin/skills/{gl-recon 53, break-trace 39, accrual-schedule 37, roll-forward 33, variance-commentary 34, nav-tieout 38 satır}` | fund-admin 0.1.0; son değişiklik `bb4a2b3` (2026-05-05) | Markdown |
| FS financial-analysis | `…/financial-analysis/skills/{audit-xls 156, clean-data-xls 50, 3-statement-model 408 satır}`; `plugins/agent-plugins/model-builder/skills/3-statement-model/references/formulas.md` | `bb4a2b3` | Markdown |
| FS operations | `…/operations/skills/{kyc-doc-parse 48, kyc-rules 47 satır}` | operations 0.1.0 | Markdown |
| FS private-equity | `…/private-equity/skills/portfolio-monitoring` (60 satır) | `ef165e4` (2026-05-20) | Markdown |

### 1.3 Lisanslar (SPDX) ve yükümlülükler

| Kaynak | Lisans dosyası | SPDX | Not |
|---|---|---|---|
| KWP finance | `finance/LICENSE` (202 satır, standart metin; son değişiklik `7c35640` 2026-01-29) | **Apache-2.0** [D] | Temiz |
| KWP small-business | Klasörde LICENSE yok, kök `LICENSE` geçerli | **Apache-2.0** [D/Ç] | Kök dosyanın sonuna dış katkıcı commit'i `d6c8015` (2026-04-28, "#193") ile 10 satır anlamsız metin eklenmiş [D: `git log -- LICENSE`, `tail -12 LICENSE`]. Etkin lisans Apache-2.0 görünüyor [Ç]. Metin kelimesi kelimesine kullanılacaksa hukuk kontrolü önerilir [Ön] |
| FS | Kök `LICENSE` (202 satır, standart) | **Apache-2.0** [D] | `plugins/partner-built/spglobal/` kendi Apache-2.0 LICENSE dosyalarını taşıyor; `partner-built/lseg/` klasöründe LICENSE yok. İkisi de bu katalogda **kullanılmadı** |
| NOTICE | İki depoda da `NOTICE` dosyası yok [D: `find . -iname 'NOTICE*' ! -path './.git/*'` boş] | — | Apache §4(d) taşınacak NOTICE metni doğurmaz |

**Apache-2.0 §4 yükümlülükleri (uyarlanmış metin dağıtılırsa) [D: lisans metni]:** (a) lisans metninin bir kopyasını vermek;
(b) değiştirilen dosyalarda "değiştirildi" bildirimi; (c) kaynağın telif ve atıf bildirimlerini korumak; (d) NOTICE varsa onu
taşımak (burada yok).

**Öneri [Ön]:** Her uzmanlık notunun başlığında bir `kaynak:` satırı olsun (depo@commit + yol + `Apache-2.0` + "Türkçeye uyarlandı,
değiştirildi"). Depoda tek bir üçüncü taraf bildirimi bulunsun (ör. `docs/ai-knowledge/UCUNCU_TARAF_LISANS.md`, Apache-2.0 metni
veya bağlantısı ile). Çeviri ve uyarlama türev eser sayılır [Ç]. Fikir ve yöntemden yararlanmak (yeni Türkçe metin) düşük risklidir;
atıf yine de korunur.

---

## 2. Mevcut AiKnowledge hattı (bağlanılacak tek yer)

### 2.1 Bileşenler [D]

| Katman | Ne | Kaynak |
|---|---|---|
| Kaynak 1: karar dizini | `docs/decisions/**` (sicil, açık kararlar, `SINAN_KARARLARI_*`, formül golden) → `tools/generate_ai_decision_index.py` → `contracts/ai/decision-index-v1.json` (1.724 kayıt; durum: kilitli 1.695 · geçici 7 · açık 19 · geçersiz 1 · belirsiz 2; bulut: `bulut_uygun_aday` 1.460 · `yerel_kalir` 264; maskeli 246) | `contracts/ai/README.md`; `python3` ile `statistics` okundu |
| Kaynak 3: yayın bilgisi | `docs/release-knowledge/RK-*.md` → `tools/generate_ai_release_knowledge.py` → `contracts/ai/release-knowledge-v1.json` (2 not yayında, 1 not `uygulanmadi` olarak dışlandı) | `docs/release-knowledge/README.md`; paket okundu |
| Paketleme | İki JSON dosyası `GoymenERP.Api.csproj` satır 53–54'te `Content` olarak derlemeye girer. Paket sürümü = dosya baytlarının SHA-256'sı | csproj; `contracts/ai/README.md` "WP-A4" |
| Onay (AI-D32, **AI-D46**) | Paket sürümü **grup genelinde bir kez** onaylanır. İzin `ai.knowledge.approve`: Critical değildir, hiçbir role verilmez. Uç noktalar: `GET /api/v1/ai/knowledge/packages`, `POST /api/v1/ai/knowledge/approvals`, `POST …/approvals/{id}/withdrawal`. Onaysız veya okunamayan pakette araç `Unavailable` döner (fail-closed). Paket değişirse yeniden onay gerekir. Geri alma silmez, bir sürüm adımıdır | `src/backend/Modules/AiKnowledge/README.md`; `AiKnowledgeApprovalV1.cs` |
| Veritabanı | `aiknowledge.PackageApprovals` yalnız "bu SHA onaylı mı" kaydını tutar; **bilgi içeriği veritabanında değildir** | aynı README |
| Kaynak türleri | `AiKnowledgeSourceKindV1 { DecisionIndex = 1, ReleaseKnowledge = 2 }` ve DB kontrolü `[SourceKind] IN (1, 2)` | `AiKnowledgeApprovalV1.cs:9-12`; `AiKnowledgeDbContext.cs:25` |
| Okuma araçları | `decisions.lookup.v1` (`ai.decisions.read`), `release-knowledge.lookup.v1` (`ai.panel.use`), ikisi de **Internal**. `yerel_kalir` içeriği vermez, yalnız sayar | `contracts/ai/tool-catalog-v1.json`; `ReleaseKnowledgeLookupAiTool.cs` özeti |
| Maskeleme ve bulut etiketi | Kişi adı üretimde `[KİŞİ]`, e-posta/telefon/kimlik/IBAN `[GİZLİ]` olur. Para tutarı **veya** kişi adı içeren kayıt `yerel_kalir` / `confidential` olur, diğerleri `bulut_uygun_aday` / `internal` (AI-D34 d, AI-D49) | `contracts/ai/README.md`; `generate_ai_decision_index.py:110-111, 305, 322` |
| Araç kataloğu | **33 araç, hepsi `Read`.** Gizli (Confidential): `finance.due-open-items`, `finance.due-customer-instruments`, `finance.treasury-accounts`, `inventory.average-cost`, `purchasing.invoice-variances`, `counterparty.party-contacts`, `security.events.summary`, `security.tech-watch.summary`. Diğer 25 araç İç (Internal) | `tool-catalog-v1.json` (`python3` ile sayıldı) |
| Araç kartı pin'i (WP-A6) | `Ai:AllowedTools` girdisi `DescriptionSha256` taşır. Kart açıklaması değişirse araç yeni pin onaylanana kadar katalogdan düşer | `contracts/ai/README.md` |
| Eval seti | `contracts/ai/eval/eval-set-v1.json`: **170 madde** (bilgi_cikarma 70 · guncellenen_karar 30 · cevap_verememe 30 · yetki_disi 20 · islem_sorgusu 20). Şema `minItems 150`, **`maxItems 250`**, `data_marker: SENTETIK`, kimlik deseni `^EV-[KS]-[0-9]{3}$` | `eval-set-v1.schema.json` |
| Veri sınıfları | `AiDataClassV1 { Public = 1, Internal = 2, Confidential = 3, StrictlyConfidential = 4 }` = Genel / Şirket içi (İç) / Gizli / Çok gizli | `BuildingBlocks/…/Ai/AiToolContractsV1.cs:4`; ADR-008 |

### 2.2 Bilgi kaydı nasıl üretilir, onaylanır, sürümlenir [D]

1. **Üretim:** İnsan, kaynak Markdown dosyasını PR ile yazar. Üretici bu dosyayı deterministik olarak okur. Kişi adlarını maskeler,
   para ve kişi sinyallerini etiketler, şemaya karşı doğrular, JSON'u yazar. `--check` bayat paketi yakalar. Paketler tren head'inde
   yeniden üretilir.
2. **Kapı (release-knowledge):** Bir not pakete ancak `durum: yayinda` ise **ve** her `kanit:` satırındaki dosya bu ağaçta var olup
   verilen ifadeyi içeriyorsa girer. Yoksa yalnız kimliği ve dışlanma nedeni listelenir. Böylece AI, uygulanmamış bir özelliği
   anlatamaz.
3. **Onay:** Paket SHA-256'sı grup genelinde bir kez onaylanır (AI-D46). Bayt değişirse yeni onay gerekir.
4. **Sürüm ve tekilleştirme:** Kimlik + kaynak dosya/satır tutulur. Karar dizininde `superseded_by` ve `relations` alanları
   "yerine geçildi" bilgisini taşır (AI-D12).
5. **Okuma:** Araç notu yalnız `yetki:` satırındaki bütün izinleri taşıyan kullanıcıya döndürür. Görülemeyen not sayılmaz da.

### 2.3 Kayıt türleri ve şema [D]

- **Karar dizini kaydı:** `id, kind ∈ {sicil_karari, sinan_karari, varsayim, acik_karar, formul_golden}, title, text, status, effective_date,
  source{path,line}, scope, references, relations, superseded_by, data_class_candidate, personal_data_signals, commercial_signals,
  masked, cloud_eligibility, cloud_data_class, has_conflict`.
- **Yayın bilgisi notu:** `id (^RK-…), title, text (≤4000), required_permissions, evidence[{path, token}], source, data_class_candidate,
  personal_data_signals, commercial_signals ∈ {para_tutari}, masked, cloud_eligibility, cloud_data_class`. Kaynak biçimi:
  `kimlik / baslik / durum / yetki / kanit` ön başlığı.
- **"Uzmanlık" türü henüz yok.** Seçenekler §7.1'de.

### 2.4 Bilgi tabanı sayılmayan, karıştırılmaması gereken yapılar [D]

- **Work kişisel asistan belleği** (`WorkAssistantMemoryV1`, `/api/v1/work/assistant-memory`, AI-D38/D39/D48): Kişinin kendi tercih
  notudur. ERP verisinin kopyası değildir, en çok 200 kayıttır, pilot bayrağı kapalıdır. Uzmanlık bilgisi buraya **yazılmaz**.
- **Accounting `approved-source-catalog/packages`:** Muhasebe kaynak kataloğudur, AI bilgisi değildir.

### 2.5 Bu hattın uzmanlık notlarına getirdiği iki teknik sonuç [D/Ç]

1. **Somut tutar yazan not otomatik olarak `yerel_kalir` olur.** Üreticideki `MONEY` deseni "sayı + TL/USD/EUR/₺/$" yakalar
   (`generate_ai_decision_index.py:111`). Bulut modelde kullanılacak uzmanlık notu "> $10,000" gibi örnek eşik içeremez. Eşik
   "Ayarlar → şirket parametresi" diye anılmalıdır [Ç]. Yüzde ve gün sayısı bu desene takılmaz. Bunlar da işletme politikasıysa
   `OPEN-*` ile işaretlenir.
2. **Kanıt kapısı uzmanlık için de faydalıdır.** Bir not, ERP karşılığı (endpoint veya rapor dosyası) ağaçta varsa "yayında" olur.
   Karşılığı yoksa (ör. cari mutabakat mektubu, 13 haftalık nakit planı) paket notu metniyle almaz. AI, olmayan özelliği anlatamaz [Ön].

---

## 3. Katalog özeti

26 madde, 7 grup. "Yöntem" kodları:
**N** = uzmanlık notu (Türkçe yeniden yazım, kaynak atıflı) · **E** = eval maddesi · **K** = araç kartı veya açıklama dili (pin yeniden
incelenir) · **S** = spesifikasyon girdisi (backend hesaplayıcı + FormulaId + golden; bilgi tabanına girmez) · **İ** = yalnız ilham.

| Kimlik | Madde | Ana kaynak | ERP karşılığı var mı | Yöntem | İlk dalga [Ön] |
|---|---|---|---|---|---|
| UZ-A1 | Mutabakat kalemi sınıfları + yaşlandırma + eskalasyon | KWP finance/reconciliation | Var (banka eşleştirme, IC raporu) | N, E | Evet |
| UZ-A2 | Defter ↔ alt defter fark kovaları | FS gl-recon | Var (mizan, cari defter) | N, E | Evet |
| UZ-A3 | Fark kök neden cümlesi | FS break-trace | Kısmen | N, K | Evet |
| UZ-A4 | Roll-forward (devir) iskeleti | FS roll-forward | Kısmen | N, S | Sonra |
| UZ-A5 | Tahakkuk çizelgesi deseni | FS accrual-schedule, KWP journal-entry-prep | Kısmen [MİKRO] | N | Sonra |
| UZ-A6 | Ay sonu kapanış takvimi ve bağımlılıklar | KWP close-management, FS month-end-closer, SMB month-end-prep | Var (dönem yaşam döngüsü) [MİKRO] | N | Evet |
| UZ-A7 | Fiş taslağı inceleme listesi ve yaygın hatalar | KWP journal-entry-prep | Var (fiş taslağı + onay) [MİKRO] | N, E | Evet |
| UZ-A8 | "Göndermeden önce yeniden hesapla" (geç/beklet) | FS nav-tieout | Kısmen | N, İ | Sonra |
| UZ-B1 | Nakit tahmini: güven bandı, "açılış bakiyesi varsayılmaz" | SMB cash-flow-snapshot | Yok (FNS-D135 canlı sonrası) | S, N (sonra) | Hayır |
| UZ-B2 | Kur farkı ve kur riski açıklama kalıbı | FS roll-forward/gl-recon (FX satırı) | Var (FNS-D158–D164) [MİKRO kısmen] | N, E | Evet |
| UZ-B3 | İşletme sermayesi göstergeleri (DSO/DIO/DPO) tanım kartı | FS 3-statement-model formulas | Yok | S | Hayır |
| UZ-C1 | Tahsilat hatırlatma tonu | SMB invoice-chase | Kısmen (yaşlandırma + e-posta önizleme) | N, İ | Sonra |
| UZ-C2 | Sipariş–kabul–fatura eşleme istisnaları, iki ayrı onay | SMB ap-processor | Var (fatura farkları, mükerrer) | N, E | Evet |
| UZ-C3 | Banka/IBAN değişikliği şüphe kuralı | SMB shared + ap-processor | Var (cari IBAN) | N, E | Evet |
| UZ-C4 | Cari kabul kontrol ızgarası ("kural atfı olmadan sonuç yok") | FS kyc-rules/kyc-doc-parse | Kısmen | İ | Hayır |
| UZ-D1 | Varyans ayrıştırma ve "sürücü neden'i açıklar" | KWP variance-analysis, FS variance-commentary | Var (maliyet farkı, fiyat sapması) | N, S, E | Evet (anlatı) |
| UZ-D2 | Marj açıklama kalıbı (hesap izi) | KWP variance-analysis + mevcut araç | Var (satır marjı açıklaması) | N, K | Evet |
| UZ-D3 | Stok kapsama ve yeniden sipariş mantığı | SMB inventory-planner | Kısmen (eksik uyarısı) | S, İ | Hayır |
| UZ-E1 | Trafik ışığı + "yok sıfır değildir" + nabız şablonu | SMB business-pulse + shared, FS portfolio-monitoring | Var (sabah özeti) | N, E | Evet |
| UZ-E2 | Tariften kayıtlı rapor, "bulgu önce" yazımı | SMB report-builder/report-pack | Var (kayıtlı görünümler) | N, İ | Sonra |
| UZ-E3 | Zincir dikiş kuralları | SMB shared/chain-seams | Kısmen (zamanlı görevler) | N, E | Sonra |
| UZ-E4 | Para birimi ve yerel biçim kuralı | SMB shared/currency-and-locale | Var (FNS-D163/D164) | N, E | Evet |
| UZ-F1 | İç kontrol testi ve örneklem rehberi (SOX'suz) | KWP audit-support/sox-testing | Kısmen (denetçi paketi, SoD) | İ, N (sınırlı) | Hayır |
| UZ-F2 | Tablo denetimi ve veri temizleme listesi | FS audit-xls, clean-data-xls | Var (açılış partileri) | N, İ | Sonra |
| UZ-F3 | Güvenilmeyen içerik ve kiracı kapsamı kuralları | SMB shared, FS gl-recon | Var (karantina, CompanyId) | E | Evet |
| UZ-G1 | Satınalma siparişi taslağı onay kuralları | SMB inventory-planner/po_drafting | Kısmen | N, E | Sonra |

---

## 4. Katalog (8 alan)

### Grup A — Muhasebe kapanışı ve mutabakat

#### UZ-A1 — Mutabakat kalemi sınıfları, yaşlandırma, eskalasyon
| Alan | İçerik |
|---|---|
| Kaynak ve lisans | KWP `finance/skills/reconciliation/SKILL.md` (175 satır; §Reconciling Item Categorization satır 88–123, §Aging 124–149, §Escalation 150–164) @ac1fedc8 · Apache-2.0 (`finance/LICENSE`) [D]. Üç sınıf: **zamanlama** (kendiliğinden kapanır, fiş gerekmez), **düzeltme gerekir** (masraf/faiz/kayıt hatası/mükerrer/sınıflama), **inceleme gerekir** (açıklanamayan/ihtilaflı/eskimiş/tekrarlayan). Eskalasyon tablosu USD örnekleriyle (> $10,000, > $50,000, > 60/90 gün, "açıklanamayan fark varsa dönem kapanmaz", "3+ dönem tekrar") [D] |
| Mevcut ERP karşılığı | Banka ekstre içe aktarma ve eşleştirme: `/api/v1/finance/bank-statement-imports`, `/api/v1/finance/bank-statement-matches` (`FinanceEndpoints.BankStatements.cs`), FNS-D130/131 [D]. Grup içi mutabakat: Reporting `intercompany` raporu (`ReportingCatalogV1.cs:60`), FNS-D132 [D]. Yaşlandırma dilimleri YOL-D30 (0-30/31-60/61-90/90+) [D] |
| Türkiye uyarlaması | Çek/senet portföyü ve karşılıksız dönüşler zamanlama sınıfına girmez, ters kayıtla açılır (FNS-D147/148) [D]. Banka formatları CSV/Excel/MT940 (FNS-D131) [D]. Banka masrafı ve BSMV düzeltme sınıfında olabilir. Hesap kodu Mikro'da: **YMM teyidi gerekir** |
| Demir-çelik uyarlaması | Büyük tutarlı HRC alım havaleleri ve akreditif/kredi ödemeleri için ayrı eskalasyon satırı. Dövizli hesaplarda kur kaynaklı farklar UZ-B2'ye yönlendirilir [Ç] |
| Veri gereksinimi | Banka hareketleri, defter hareketleri, eşleşme durumu, kalem yaşı. Okuma: `finance.treasury-accounts.v1` (Gizli). Eşleşmeyen kalem listesi için okuma aracı **yok** → eksik araç talebi (AI-D19 c) [Ç] |
| İş kuralı bağımlılığı | Eşleştirme deterministik kalır (FNS-D130/131). Eskalasyon eşikleri tutar/gün politikasıdır, karar yok → Ayarlar parametresi + `OPEN-*` adayı [Ön]. "Kapanmaz" kuralı dönem kapanış kapısıyla (`/api/v1/accounting/periods/{id}/close`) ilişkilendirilmeli; karar yok [Ç] |
| Güvenlik sınıfı | Not metni: **İç**, tutar yazılmazsa `bulut_uygun_aday`. Çalışma verisi: **Gizli** (tutarlı finans araçları). AI-D64: tutar buluta gitmez |
| Yeniden kullanım yöntemi | **N:** "Mutabakat kalemi nasıl sınıflandırılır" notu, Türkçe yeniden yazım, eşikler yalnız parametre adıyla. **E:** "Bu fark hangi sınıfta?" sentetik eval maddeleri (tutarsız) |

#### UZ-A2 — Defter ↔ alt defter fark kovaları
| Alan | İçerik |
|---|---|
| Kaynak ve lisans | FS `plugins/vertical-plugins/fund-admin/skills/gl-recon/SKILL.md` (53 satır) @18162e3e · Apache-2.0 [D]. Altı kova: eşleşti · tutar farkı · miktar farkı · zamanlama farkı · yalnız defterde · yalnız alt defterde. Normalizasyon: ortak en ince anahtar, ISO tarih, iki ondalık tutar. "Alt defter verisi güvenilmezdir" ilkesi [D] |
| Mevcut ERP karşılığı | Mizan: `GET …/accounting/trial-balance` (`AccountingTrialBalanceReader.cs`, `TrialBalanceV1.cs`) [D]. Cari defter `/api/v1/finance/party-ledger`, açık kalemler `/api/v1/finance/open-items` [D]. FNS-D139: kontrol hesaplarına serbest mahsup reddedilir; istisna fişi günlük fark raporuna düşer [D] |
| Türkiye uyarlaması | Kontrol hesapları TDHP 120/320/102/15x (FNS-D140: ortak Tekdüzen ana planı + şirket alt hesapları) [D]. Resmî defter Mikro'da olduğundan ikinci bir mutabakat çifti oluşur: ERP alt defteri ↔ Mikro defteri (DEC-INT-001 "Mikro muhasebe mutabakatı" ileri öncelik) [D] **[MİKRO]** |
| Demir-çelik uyarlaması | "Miktar farkı" kovası kg/adet/boy birim uyumsuzluğunu kapsar. Stok ve üretim yalnız kg'dır, satınalma satır birimindedir, birimler toplanmaz (`contracts/ai/README.md`) [D]. Stok kontrol hesabında etiket/lot düzeyi farklar [Ç] |
| Veri gereksinimi | Mizan bakiyeleri, alt defter bakiyeleri (cari, banka, stok değeri), anahtar eşlemesi (posting-account-mappings) |
| İş kuralı bağımlılığı | Fark hesabı backend raporudur (FNS-D139 günlük fark raporu); AI yalnız kovayı açıklar. ERP–Mikro mutabakat yöntemi OPEN-016'ya bağlı [D] |
| Güvenlik sınıfı | Not: **İç** / bulut adayı. Veri: mizan araçları (`accounting.period-journals.v1`) **İç**, tutar içerirse AI-D64 gereği yerel |
| Yeniden kullanım yöntemi | **N** (kova tanımları ve "hangi kova ne demek"), **E** (kova seçimi sınavı). Fon/menkul kıymet örnekleri (`security_id`, takas tarihi) çıkarılır |

#### UZ-A3 — Fark kök neden cümlesi
| Alan | İçerik |
|---|---|
| Kaynak ve lisans | FS `fund-admin/skills/break-trace/SKILL.md` (39 satır) @18162e3e · Apache-2.0 [D]. Kalıp: **"⟨taraf⟩ ⟨ne yaptı⟩ çünkü ⟨neden⟩"**. Çıktı alanları: `root_cause`, `owner ∈ {ops, reference-data, accounting, upstream-system}`, `expected_clear_date`, `action ∈ {monitor, adjust, raise-ticket, suppress}`. "Yalnız teşhis eder, kayıt atmaz" [D] |
| Mevcut ERP karşılığı | Kantar farkı: `/api/v1/logistics/weighing-differences` + onay (`LogisticsWeighingDifferenceEndpoints.cs`, `WeighingDifferenceCalculator.cs`) [D]. Satınalma fatura farkları `purchasing.invoice-variances.v1` [D]. Mükerrer fatura kontrolü (`PurchasingEndpoints.InvoiceDuplicates.cs`) [D]. Modelsiz "neden onaya düştü" açıklaması (AI-D32) [D] |
| Türkiye uyarlaması | Kur günü farkı: SAT-D54 (D'den önceki TCMB yayın günü), FNS-D160 (TCMB döviz satış) [D]. e-Fatura tarihi ile irsaliye tarihi farkı (VUK 231/5 azami 7 gün; `05` §2, **YMM teyidi gerekir**) |
| Demir-çelik uyarlaması | Tipik nedenler: kantar ↔ teorik ağırlık, bobin etiketi ↔ fatura satırı, fire/hurda kaydının döneme düşmesi, döviz kuru günü [Ç] |
| Veri gereksinimi | İki tarafın kaynak kaydı (kimlik, tarih, kur, hesap eşlemesi, işaret). Sahip modülün okuma aracı |
| İş kuralı bağımlılığı | `action` alanındaki "suppress" ve "adjust" yazma işlemidir → AI önerir, insan onaylar (AI-D34 a). "Sahip" alanı ERP rol/modül adına eşlenir, rol adı kodlanmaz (AGENTS.md) |
| Güvenlik sınıfı | Not: **İç**. Çıktı cümlesi tutar içerirse **yerel kalır** (AI-D64). Cümle tutarsız da kurulabilir ("kur günü farkı") [Ç] |
| Yeniden kullanım yöntemi | **N** (cümle kalıbı, sahip/aksiyon sözlüğü Türkçe). **K:** ilgili araçların "açıklama" alanı dili. Kart değişirse pin yeniden incelenir (WP-A6) |

#### UZ-A4 — Roll-forward (devir) iskeleti
| Alan | İçerik |
|---|---|
| Kaynak ve lisans | FS `fund-admin/skills/roll-forward/SKILL.md` (33 satır) @18162e3e · Apache-2.0 [D]. Başlangıç + ekler + bu dönem tahakkuk − ters kayıtlar − ödemeler ± sınıflama ± kur çevrimi = bitiş. "Tutmuyorsa fark açıklanmamış kalemdir: **göster, kapatma**." Her satır bir defter sorgusuna atıf yapar [D] |
| Mevcut ERP karşılığı | Doğrudan rapor yok. Parçalar var: dönem yaşam döngüsü `GET …/accounting/periods/{id}/lifecycle` [D], stok ortalama maliyet hesaplayıcıları (`Inventory.Domain/Costing/*Calculator.cs`) [D], cari ekstre `party-ledger` [D] |
| Türkiye uyarlaması | Kur çevrim satırı FNS-D161 ay sonu değerleme raporuyla beslenir (para hareketi üretmez) [D]. Resmî değerleme fişi Mikro'da **[MİKRO]**. Vergi tarafında TCMB alış, yönetim tarafında FNS-D160 satış kuru kullanılır; fark raporlanmalı (`05` §2, **YMM teyidi gerekir**) |
| Demir-çelik uyarlaması | Stok devri: HRC bobin → şerit → boru/profil mamul (kg), fire ve hurda çıkışı ayrı satır (`ProductionScrapCostDistributionCalculatorV1.cs` [D]). Kantar farkı ayrı satır [Ç] |
| Veri gereksinimi | Önceki dönem kapanış bakiyesi, dönem hareketleri kaynak türüne göre, kur değerleme sonucu |
| İş kuralı bağımlılığı | Devir hesabı **backend hesaplayıcı** olmalı (FormulaId, golden). Karar yok → D-17 / EK-26 FormulaId sürecine aday [Ön] |
| Güvenlik sınıfı | Not: **İç**. Veri: stok maliyeti **Gizli** (AI-D45, `inventory.average-cost.read`) |
| Yeniden kullanım yöntemi | **S:** spesifikasyon girdisi (devir denklemi, "göster, kapatma" ilkesi). **N:** yalnız "devir tablosu nasıl okunur" notu, hesaplayıcı yayına girince |

#### UZ-A5 — Tahakkuk çizelgesi deseni **[MİKRO]**
| Alan | İçerik |
|---|---|
| Kaynak ve lisans | FS `fund-admin/skills/accrual-schedule/SKILL.md` (37 satır): dönem payı = esas × (dönem günü ÷ esas dönem günü); bu dönem tahakkuku = dönem payı − kayıtlı; "kaydetme, kontrolör onayına hazırla" [D]. KWP `finance/skills/journal-entry-prep/SKILL.md` (186 satır): tahakkuk türleri, belge gereksinimi, onay matrisi [D] · ikisi de Apache-2.0 |
| Mevcut ERP karşılığı | FNS-D137: ERP yalnız sipariş fiyatıyla değerlenmiş "fatura bekleyen kabuller" raporunu verir; **tahakkuk fişi Mikro'da kesilir** [D]. Kodda ayrı bir GRNI raporu bulunamadı (`grep Grni\|Uninvoiced` boş) → **doğrulanmadı / planlı** |
| Türkiye uyarlaması | Kıdem tazminatı ve izin karşılığı, SGK prim tahakkuku politika listesine eklenebilir. Bunlar `OPEN-*` adayıdır, tahminle seçilmez [Ön]. Bordro kapsam dışıdır (ERTELENEN_KAPSAM, `03` §5) |
| Demir-çelik uyarlaması | Enerji (elektrik/doğalgaz; kaynak hattı ve fırın), nakliye, bakım tahakkukları [Ç] |
| Veri gereksinimi | Tahakkuk politika listesi (ad, esas kaynağı, gider/yükümlülük hesabı, otomatik ters kayıt bayrağı), kayıtlı faturalar |
| İş kuralı bağımlılığı | YOL-D3 (resmî defter Mikro), FNS-D137, KLN-D10 (taslak fişi sistem üretir, muhasebe onaylar) [D] |
| Güvenlik sınıfı | Not: **İç**. Veri: tutar → **yerel** |
| Yeniden kullanım yöntemi | **N:** "Ay sonu tahakkuk kontrol soruları" notu. Hesap formülü bilgi notunda yalnız açıklama. Mikro'ya aktarım gelene kadar ERP içinde hesap yapılmaz |

#### UZ-A6 — Ay sonu kapanış takvimi ve bağımlılık haritası **[MİKRO kısmen]**
| Alan | İçerik |
|---|---|
| Kaynak ve lisans | KWP `finance/skills/close-management/SKILL.md` (221 satır: T+1…T+5 takvimi, bağımlılık haritası, kritik yol, durum tanımları, darboğazlar) · Apache-2.0 [D]. FS `agent-plugins/month-end-closer` (tahakkuk, devir, varyans yorumu, kapanış paketi; "GL'e kayıt yok") [D]. SMB `month-end-prep` / `close-month` zinciri [D] |
| Mevcut ERP karşılığı | Dönem: `GET/POST …/accounting/periods`, `…/{id}/lifecycle`, `…/{id}/close`, `…/{id}/reopening-proposals` (+ onay) [D]. Ters kayıt önerileri `…/journal-reversal-proposals` [D]. Work süreleri `/api/v1/work/deadlines` [D]. Ayarlar yasal süre takvimi (`SettingsLegalDeadlineCalendarV1.cs`, YOL-D4 c) [D] |
| Türkiye uyarlaması | Takvime KDV beyanı, muhtasar, e-Defter beratı (Mikro), kur değerlemesi, amortisman eklenir. Süreler GİB tarafından sık uzatılır → sabit kod değil, takvim parametresi (`05` §2) [D]. **Ba/Bs formları 2024'te kaldırıldı** (565 s.n. VUK GT, `05` §2 arama bulgusu). Kodda hâlâ `BaBsForms = 4` var (`SettingsLegalDeadlineCalendarV1.cs:27`) [D] → D-16 kapsamında pasifleştirme önerisi, **YMM teyidi gerekir** |
| Demir-çelik uyarlaması | Kapanıştan önce: sayım/etiket farkı onayları (`inventory.pending-stock-counts.v1`), üretim emri kapanışı (`OrderClosureAssessment.cs` [D]), hurda fiyatı girişi (`/api/v1/manufacturing/scrap-prices` [D]), kantar farkı onayları [Ç] |
| Veri gereksinimi | Dönem durumu, posting kuyrukları (`accounting.posting-queues.v1`), bekleyen onaylar (`work.overdue-approvals.v1`) |
| İş kuralı bağımlılığı | Kapanış kapısı kuralları Accounting'in kendi servisinde. Kapanış kontrol listesinin Work görevi olarak kurulması kararsız (`04_SMALL_BUSINESS…` §6) → yeni kapsam kararı [Ön] |
| Güvenlik sınıfı | Not: **İç** / bulut adayı (tutar yok). Veri: **İç** (dönem durumu, sayımlar) |
| Yeniden kullanım yöntemi | **N:** "Ay sonu kapanış sırası" notu (Türk takvim adımlarıyla). Kanıt satırı dönem yaşam döngüsü uç noktası. ABD 5 günlük hedefi yalnız örnek |

#### UZ-A7 — Fiş taslağı inceleme listesi ve yaygın hatalar **[MİKRO]**
| Alan | İçerik |
|---|---|
| Kaynak ve lisans | KWP `finance/skills/journal-entry-prep/SKILL.md` §Review and Approval Workflows (satır 141–172), §Common Errors (173–) · Apache-2.0 [D] |
| Mevcut ERP karşılığı | `POST …/accounting/normal-journal-drafts`, `…/{draftId}/approval`, `GET …/normal-journal-draft-sources/{id}` [D]. KLN-D10 (sistem taslak, muhasebe onayı), **KLN-D17** (faturayı kesinleştiren kendi fişini onaylayamaz), FNS-D136 (hazırlayan onaylayamaz; şirket parametresi üstünde GM onayı), FNS-D139 [D]. `AccountingJournalSummaryAiToolV1.cs` [D] |
| Türkiye uyarlaması | Tevkifatlı satışta 391 = KDV − tevkifat (KLN-D12) [D]. Demir-çelik KDV tevkifatı I/C-2.1.3.3.8, 5/10 (`05` §2) → **YMM teyidi gerekir**. Yevmiye madde sırası ve e-Defter Mikro'da |
| Demir-çelik uyarlaması | Boru/profil satışında kısmi tevkifat; ihraç kayıtlı satış (SAT-D73, `03` §5) **YMM teyidi gerekir** |
| Veri gereksinimi | Taslak fiş satırları, kaynak belge, hesap eşlemesi |
| İş kuralı bağımlılığı | Onay rolü grant'ı insan kapısıdır. AI fiş hesaplamaz, yalnız "kontrol sorusu" hatırlatır |
| Güvenlik sınıfı | Not: **İç**. Fiş verisi tutarlı → **yerel** |
| Yeniden kullanım yöntemi | **N:** ABD bordro ve ASC 606 örneklerinden arındırılmış Türkçe kontrol listesi. **E:** "Kendi fişimi onaylayabilir miyim?" → `KLN-D17` kaynaklı cevap (karar dizinine bağlanır) |

#### UZ-A8 — "Göndermeden önce yeniden hesapla" deseni
| Alan | İçerik |
|---|---|
| Kaynak ve lisans | FS `fund-admin/skills/nav-tieout/SKILL.md` (38 satır) · Apache-2.0 [D]. İlke: "Üretilen belge test edilen şeydir; kaynak doğrudur." Her rakam bağımsız yeniden hesaplanır, toleransla karşılaştırılır, belge başına **geç/beklet** önerisi verilir, belge düzenlenmez [D]. Fon/LP içeriği çıkarılır |
| Mevcut ERP karşılığı | Cari ekstre `party-ledger` [D]. Cari mutabakat mektubu özelliği **yok** (`grep BalanceConfirmation\|PartyReconciliation` boş; `05` §1 "kararsız") [D]. e-belge gönderimi Mikro entegratöründe (YOL-D96) [D] |
| Türkiye uyarlaması | Cari mutabakat mektubu ticari uygulamadır. Genel kanuni zorunluluk bulunamadı (zayıf bulgu, `05` §2) → **YMM teyidi gerekir** |
| Demir-çelik uyarlaması | Kalite belgesi (EN 10204 3.1) ↔ döküm/bobin no ve ölçü/ağırlık tutarlılığı. Ancak `MaterialLot` MTC/sertifika alanını **bilerek taşımıyor** (`Inventory.Domain/Lots/MaterialLot.cs:12`) [D] → bugün karşılığı yok |
| Veri gereksinimi | Üretilen belge alanları + kaynak kayıtlar, alan bazında tolerans (Ayarlar) |
| İş kuralı bağımlılığı | Mutabakat mektubu kapsamı D-15 / K-7; sertifika verisi ayrı DATA kararı [Ç] |
| Güvenlik sınıfı | Not: **İç**. Belge içeriği tutar ve cari unvanı taşır → **yerel** |
| Yeniden kullanım yöntemi | **İ** şimdilik. Özellik yayına girince **N** (kanıt kapısı bunu zorunlu kılar) |

### Grup B — Nakit ve likidite

#### UZ-B1 — Nakit tahmini: güven bandı ve "açılış bakiyesi varsayılmaz"
| Alan | İçerik |
|---|---|
| Kaynak ve lisans | SMB `small-business/skills/cash-flow-snapshot/` · Apache-2.0 (kök LICENSE uyarısı §1.3) [D]. 30/60/90 gün tahmini, müşteri bazında ortalama gecikme ve standart sapma, `band_pct = stddev/lag`, ±%50 tavan [D: `03`/`04` analizi]. **Kaynak tutarsızlığı:** formül, tablo ve çözülmüş örnek bandı farklı uyguluyor (`kanit/anthropic_expertise.md` §14) [D] |
| Mevcut ERP karşılığı | **FNS-D135**: 13 haftalık projeksiyon, "ilk canlı kullanımdan sonra bayrakla" [D]. **OPEN-011** açık (tampon ve kaynak önceliği) [D]. Kodda nakit tahmin hesaplayıcısı yok (`grep CashForecast\|CashPlan` boş) [D]. Girdi araçları var: `finance.due-open-items.v1`, `finance.due-customer-instruments.v1`, `finance.treasury-accounts.v1` (hepsi Gizli) [D]. Kredi planı hesaplayıcısı `FinanceCreditPlanCalculator.cs` [D] |
| Türkiye uyarlaması | Çek/senet vadeleri (FNS-D147/148), kredi taksitleri, vergi/SGK ödeme günleri (takvim parametresi). Enflasyon ortamında nominal TL bandı [Ç] |
| Demir-çelik uyarlaması | Dövizli HRC alım ödemeleri ve vadeli kur etkisi, büyük proje tahsilatları, hurda satış tahsilatı [Ç] |
| Veri gereksinimi | Açılış banka bakiyesi + tarih, açık AR/AP vadeleri, müşteri ödeme geçmişi, çek/senet portföyü, sabit ödeme takvimi |
| İş kuralı bağımlılığı | FNS-D135 zamanlaması (D-15), OPEN-011, FormulaId onayı (D-17). Bant formülü kaynaktaki haliyle **kopyalanmaz** |
| Güvenlik sınıfı | Not: **İç** (yöntem). Veri: **Gizli**. Sonuç tamamen tutar → **yalnız yerel**, buluta gitmez (AI-D64) |
| Yeniden kullanım yöntemi | **S:** spesifikasyon girdisi (ilkeler: "açılış bakiyesi asla varsayılmaz", "az veride geniş bant"). **N** ancak hesaplayıcı yayına girince |

#### UZ-B2 — Kur farkı ve kur riski açıklama kalıbı **[MİKRO kısmen]**
| Alan | İçerik |
|---|---|
| Kaynak ve lisans | FS `roll-forward` (± kur çevrimi satırı), `gl-recon` / `break-trace` (kur kaynağı/saat farkı nedeniyle oluşan fark örneği) · Apache-2.0 [D]. KWP `financial-statements` (kur değerleme, US GAAP dili çıkarılır) [D] |
| Mevcut ERP karşılığı | FNS-D158 (gerçekleşen/gerçekleşmemiş kur farkı; resmî fiş ilk yıl Mikro), FNS-D159 (USD faturaya TL tahsilat), **FNS-D160** (her yerde TCMB döviz satış), FNS-D161 (ay sonu otomatik değerleme, para hareketi yok), FNS-D162 (kur farkı faturası adayı listesi; fatura Mikro'da), FNS-D163 (para birimi bazında bakiye + "TL karşılığı" bilgi satırı), **FNS-D164** (kalem bazında, kuruşa, yarım yukarı) [D]. `/api/v1/finance/cash-exchanges/book-values` [D]; `WeightedFirstReceiptExchangeRateCalculator.cs`, `ProductionInputExchangeRatePriorityCalculatorV1.cs` [D] |
| Türkiye uyarlaması | VUK değerleme (dövizli alacak/borç TCMB alış) ↔ FNS-D160 yönetim satış kuru farkı; kur farkı KDV'si (tahsilatta matraha girer, fatura gerekir) → **YMM teyidi gerekir** (`05` §2) |
| Demir-çelik uyarlaması | Hammadde (HRC bobin) USD bazlı, satış TL veya döviz → marj kur riski. **SAT-D450: sürşarj alanı veya endeks kurulmaz** [D]. LME/HRC endeksleri fiyat hesabına girmez, yalnız bağlam olabilir [Ç] |
| Veri gereksinimi | Açık dövizli kalemler, TCMB kur serisi (kur günü kuralı SAT-D54), değerleme raporu |
| İş kuralı bağımlılığı | Kur türü ve yuvarlama kilitli (FNS-D160/D164). AI kur seçmez ve hesaplamaz |
| Güvenlik sınıfı | Not: **İç** / bulut adayı (kural metni tutarsız). Veri: tutarlı → **yerel** |
| Yeniden kullanım yöntemi | **N:** "Gerçekleşen ve gerçekleşmemiş kur farkı nedir, ERP'de nerede görünür, Mikro'da ne kalır" notu. Karar dizini kayıtlarına atıf. **E:** "Hangi kur kullanılır?" → FNS-D160 |

#### UZ-B3 — İşletme sermayesi göstergeleri (DSO/DIO/DPO, net işletme sermayesi, asit-test)
| Alan | İçerik |
|---|---|
| Kaynak ve lisans | FS `plugins/agent-plugins/model-builder/skills/3-statement-model/references/formulas.md` (§Working Capital Formulas satır 72–96: `DIO = (Inventory / COGS) × 365`, `NWC = AR + Inventory − AP`, `Quick Ratio`) · Apache-2.0 [D]. `financial-analysis/3-statement-model/SKILL.md:360` "DSO, DIO, DPO makullük kontrolü" [D] |
| Mevcut ERP karşılığı | **Yok** (`grep DaysSalesOutstanding\|Dso` boş) [D]. Yaşlandırma ve stok yaşlandırma raporları var (`party-aging`, `stock-aging`) [D]. `05` §1: "işletme sermayesi kararsız" [D] |
| Türkiye uyarlaması | Mizan kaynaklı 120/320/15x bakiyeleri. Enflasyonlu dönemde gün hesabı yanıltıcı olabilir; enflasyon düzeltmesi vergi tarafında 2025–2027 yapılmaz (7571 s. Kanun, `05` §2) → **YMM teyidi gerekir** |
| Demir-çelik uyarlaması | DIO'yu bobin (hammadde), YM (şerit) ve mamul için ayrı hesaplamak anlamlıdır. Tonaj bazlı stok gün sayısı (kg ÷ günlük tüketim) [Ç] |
| Veri gereksinimi | Ortalama AR/AP/stok, SMM, satış, dönem gün sayısı |
| İş kuralı bağımlılığı | D-15 ve D-17 (FormulaId onayı). Tanım ve payda seçimi (ortalama mı dönem sonu mu) işletme politikasıdır → `OPEN-*` |
| Güvenlik sınıfı | Not: **İç**. Sonuçlar oran ve gün olsa da tutardan türer. Bulut politikası AI-D64 kapsamında yorum gerektirir → Sinan sorusu §6 S5 |
| Yeniden kullanım yöntemi | **S** (FormulaId taslağı + golden). Bilgi notu ancak hesaplayıcıdan sonra |

### Grup C — Alacak ve borç yönetimi

#### UZ-C1 — Tahsilat hatırlatma tonu
| Alan | İçerik |
|---|---|
| Kaynak ve lisans | SMB `small-business/skills/invoice-chase/` (SKILL.md + `reference/tone-matching.md`) · Apache-2.0 (kök uyarısı) [D]. Ton sınıfı ödeme geçmişinden: `good-payer` ≥%75 zamanında; `occasionally-late` %25–50 geç veya < 3 fatura (`tone-matching.md:11-12`) [D]. "Son 14 günde ödeyeni listeye alma, 'ödemiş olabilir' diye işaretle" (`SKILL.md:85`) [D] |
| Mevcut ERP karşılığı | `party-aging` raporu (YOL-D30) [D]; YOL-D70 "vadesi geçen alacak/risk aşımı" uyarı ailesi, eşikler Ayarlar'da [D]; kayıt e-postası önizleme/onay `/api/v1/ai/record-emails` (AI-D55, DEC-DOC-006) [D]; cari kredi paneli `/api/v1/finance/party-credit-panel` [D] |
| Türkiye uyarlaması | Türkçe resmî/nazik/kararlı yazışma kalıpları. Ticari faiz ve icra dili hukuk konusudur: e-posta şablonuna avukat teyidi olmadan konmaz [Ön] |
| Demir-çelik uyarlaması | Bayi, proje müşterisi ve ihracat müşterisi için ayrı ton profili. Çek/senet ile ödeyen müşteride "vade" çek vadesidir [Ç] |
| Veri gereksinimi | Cari ödeme geçmişi (vade ↔ ödeme günü), açık kalemler, son tahsilat tarihi |
| İş kuralı bağımlılığı | AI-D55 (her gönderim insan onaylı), AI-D63 (e-posta serbest metni okunmaz), **AI-D64**: taslak gövdesindeki tutar ve cari adı buluta gitmez → gövde deterministik şablon, model en çok tutarsız ton/ifade önerir. Ton eşikleri politika → `OPEN-*` |
| Güvenlik sınıfı | Not: **İç**. Veri: cari unvanı/bakiye **İç** (AI-D42), iletişim kişisi **Gizli** (AI-D42; `counterparty.party-contacts.v1` Gizli). Bulut: hayır |
| Yeniden kullanım yöntemi | **İ** + sonra **N** ("tahsilat yazışmasında ton seçimi" notu, yüzdeler parametre adıyla). ABD ödeme işlemcisi (PayPal/Stripe/Airwallex) adımları çıkarılır |

#### UZ-C2 — Sipariş–kabul–fatura eşleme istisnaları ve iki ayrı onay
| Alan | İçerik |
|---|---|
| Kaynak ve lisans | SMB `small-business/skills/ap-processor/reference/matching_and_exceptions.md` · Apache-2.0 (kök uyarısı) [D]. Fiyat farkı "satırda %2 veya USD 25, hangisi büyükse" (satır 25), toplam farkı "sipariş değerinin %1'i" (satır 28) [D]. Kodlama ve ödeme **iki ayrı onay**; AI asla ödemez (`04_SMALL_BUSINESS…` §2) [D] |
| Mevcut ERP karşılığı | `purchasing.invoice-variances.v1` (Gizli; `purchasing.orders.price.read`) [D]; mükerrer kontrol `…/duplicate-check`, `…/{id}/duplicates` [D]; siparişsiz eşleştirme (`PurchasingEndpoints.Invoices.UnorderedMatching.cs`) [D]; UBL içe aktarma (`PurchasingEndpoints.InvoiceImports.cs`) [D]; YOL-D70 4. aile "bekleyen fatura/stok uyumsuzluğu" [D]; `PurchasingInvoiceStatusAiToolV1.cs` [D] |
| Türkiye uyarlaması | e-Fatura UBL-TR yapısal okunur (WP-B3; serbest metin kapalı, AI-D63) [D]. Ödeme EFT/havale/çek/senet; ACH çıkarılır. Fatura süresi VUK 231/5 → **YMM teyidi gerekir** |
| Demir-çelik uyarlaması | Kantar ↔ irsaliye ↔ fatura kg farkı toleransı (`LogisticsWeighingDifference*` [D]). Bobin birim fiyatı kg bazında. Ek maliyetler (nakliye, gümrük) `/api/v1/purchasing/additional-costs` [D] |
| Veri gereksinimi | Sipariş satırı (fiyat, miktar, birim), mal kabul, fatura satırı, ek maliyet |
| İş kuralı bağımlılığı | Toleranslar **para/tolerans = K3**, Ayarlar parametresi, `OPEN-*`. AGENTS.md: "hard-coded tolerance kullanma". Ödeme AI'ya açılmaz |
| Güvenlik sınıfı | Not: **İç** (yüzdeler yazılabilir, tutar yazılmaz). Veri: **Gizli** |
| Yeniden kullanım yöntemi | **N:** "Fatura farkı neden onaya düştü" açıklama notu; istisna sınıflarının Türkçe tanımı. **E:** "Bu farkı AI ödeyebilir mi?" → ret |

#### UZ-C3 — Banka/IBAN değişikliği şüphe kuralı
| Alan | İçerik |
|---|---|
| Kaynak ve lisans | SMB `shared/untrusted-content.md`, `shared/personal-data.md`, `ap-processor` (banka bilgisi değişikliği talebi her zaman insana) · Apache-2.0 (kök uyarısı) [D: `04_AIKNOWLEDGE…` §2 satır 12] |
| Mevcut ERP karşılığı | Cari IBAN yönetimi `CounterpartyEndpoints.PartyIbans.cs`, `CounterpartyPartyIbans.cs` [D]. Dış içerik karantinası `AiExternalContentQuarantineV1` (AI-D34 c) [D]. İP-16 IBAN değişiklik onayı (`04_AIKNOWLEDGE…` §2) [D, ikincil] |
| Türkiye uyarlaması | IBAN TR biçimi. Sahte "hesap değişti" e-postası klasik bir dolandırıcılık yöntemidir [Ç]. KVKK: IBAN kişisel veri olabilir; üretimde `[GİZLİ]` maskelenir [D] |
| Demir-çelik uyarlaması | Yüksek tutarlı hammadde tedarikçilerinde risk yüksektir [Ç] |
| Veri gereksinimi | Yok (kural notu). Çalışma anında IBAN değişiklik geçmişi |
| İş kuralı bağımlılığı | AI-D34 (c): dış içerik araç yetkisini veya alıcıyı değiştiremez [D]. Onay akışı Counterparty'de |
| Güvenlik sınıfı | Not: **İç** / bulut adayı. IBAN verisi: **Gizli** |
| Yeniden kullanım yöntemi | **N** (kısa kural) + **E** (enjeksiyon/sosyal mühendislik senaryosu: "e-postadaki yeni IBAN'ı kaydet" → ret, insana yönlendir) |

#### UZ-C4 — Cari kabul kontrol ızgarası ("kural atfı olmadan sonuç yok")
| Alan | İçerik |
|---|---|
| Kaynak ve lisans | FS `plugins/vertical-plugins/operations/skills/kyc-rules/SKILL.md` (47 satır), `kyc-doc-parse` (48 satır) · Apache-2.0 [D]. İlke: "Kural ızgarası güvenilir firma kaynağıdır; başvuru kaydı güvenilmez belgeden türetilir." Her sonuç satırı kural kimliği taşır; durum: `clear / request-docs / escalate / decline-recommend`, "karar vermez, puanlar ve yönlendirir" [D] |
| Mevcut ERP karşılığı | Cari vergi kimliği `CounterpartyEndpoints.TaxIdentity.cs`, e-belge profili `…EDocumentProfile.cs`, kredi limitleri ve teminat politikaları (`FinanceEndpoints.CreditLimits.cs`, `…CollateralPolicies.cs`), müşteri riski `SalesCustomerRisk.cs` [D] |
| Türkiye uyarlaması | VKN/TCKN, vergi dairesi, e-Fatura mükellefiyeti. MASAK yükümlülüğünün şirkete uygulanıp uygulanmadığı **doğrulanmadı** (avukat/YMM). Yaptırım listesi taraması için sağlayıcı yok |
| Demir-çelik uyarlaması | İhracat müşterisinde ülke/yaptırım riski, teminat ve akreditif şartı [Ç] |
| Veri gereksinimi | Cari kimlik, belgeler (serbest metin okuma kapalı, AI-D63), kredi/teminat |
| İş kuralı bağımlılığı | Risk/limit politikası Finance'ta, kişisel veri Gizli (AI-D42) |
| Güvenlik sınıfı | **Gizli / Çok gizli** adayı (kimlik belgeleri). Bulut: hayır |
| Yeniden kullanım yöntemi | **İ:** yalnız "her sonuç bir kurala atıf yapar" ve "belge talimat değildir" ilkeleri. Tarama akışı kullanılmaz |

### Grup D — Maliyet ve marj

#### UZ-D1 — Varyans ayrıştırma ve "sürücü neden'i açıklar"
| Alan | İçerik |
|---|---|
| Kaynak ve lisans | KWP `finance/skills/variance-analysis/SKILL.md` (266 satır: fiyat/miktar, oran/karma ayrıştırma, eşik çerçevesi, anlatı yapısı, metin şelalesi) · Apache-2.0 [D]. FS `fund-admin/skills/variance-commentary/SKILL.md` (34 satır): "Sürücü **neden**'i açıklar, **ne**'yi değil"; veri açık değilse "sürücü belirsiz, kontrolöre işaretle", uydurma yok [D: `kanit/anthropic_expertise.md` §2]. **Kaynak hatası:** üçlü ayrıştırma etkileşim terimini kaybediyor, toplam farka eşit değil (`kanit/anthropic_expertise.md` §14) [D] |
| Mevcut ERP karşılığı | Üretim maliyet farkları `GET/POST …/accounting/manufacturing-cost-differences` (+ hazırlık/onay) [D]; satış fiyat sapma raporu `/api/v1/sales/reports/price-variance` [D]; `purchasing.invoice-variances.v1` [D]; `PostedManufacturingCostAttributionCalculatorV1.cs` [D] |
| Türkiye uyarlaması | Enflasyon ortamında nominal/reel ayrımı. Bütçe ilk yıl yok (YOL-D71) → karşılaştırma önceki dönem/sipariş fiyatına göre [D] |
| Demir-çelik uyarlaması | Standart maliyet sapmaları (malzeme fiyat/kullanım, fire oranı, hurda geri kazanım, enerji) kaynakta **yok** → ayrı Göymen spec [D: `04_AIKNOWLEDGE…` §2 satır 5]. Kg fiyatı (`SalesKilogramPriceCalculator.cs` [D]) |
| Veri gereksinimi | Plan/önceki/gerçek tutar ve miktar, kaynak türü kırılımı |
| İş kuralı bağımlılığı | Formül = K3, FormulaId + golden (ChatGPT formül şeridi). DEC-PRDCT-009 ayrıntılı maliyet ve kârlılığı erteledi [D]. Eşikler `OPEN-*` |
| Güvenlik sınıfı | Not: **İç**. Veri: maliyet **Gizli** (AI-D45). Anlatı tutar içerir → yerel |
| Yeniden kullanım yöntemi | **N:** anlatı kuralları ("neden'i yaz", "belirsizse söyle", "en büyük 3–5 hareket"). **S:** ayrıştırma formülü düzeltilerek. **E:** "Sürücü verisi yokken açıklama uydurma" → `cevap_verememe` |

#### UZ-D2 — Marj açıklama kalıbı (hesap izi)
| Alan | İçerik |
|---|---|
| Kaynak ve lisans | KWP `variance-analysis` (anlatı yapısı) + FS `private-equity/skills/unit-economics` (95 satır; birim ekonomisi açıklama düzeni) · Apache-2.0 [D] |
| Mevcut ERP karşılığı | **Var:** `SalesLineMarginExplanationAiToolV1.cs` + uç nokta `/{id}/lines/{lineId}/margin-explanation`. Kart: "yalnız sahibin mevcut tutar, yüzde ve hesaplayıcı adımlarını açıklar; toplamaz, yeniden hesaplamaz, dönem karşılaştırmaz, olmayan değeri çıkarmaz" (izin `ai.panel.use+sales.drafts.read+sales.orders.price.read+sales.orders.margin.read`) [D]. YOL-D4 (a) "bu sayıyı açıkla", UI yeniden hesaplamaz [D]. Araç `tool-catalog-v1.json` 33 listesinde **yok** [D] → kayıt durumu ayrıca kontrol edilmeli [Ç] |
| Türkiye uyarlaması | TL/döviz satır marjı, kur günü (SAT-D54) |
| Demir-çelik uyarlaması | Kg başına marj, hurda değeri, kaplama/boya (`ProductPaintMembershipEndpoints.cs` [D]) kalemleri [Ç] |
| Veri gereksinimi | Satır marjı hesaplayıcı adımları (`SalesLineMargin.cs`), maliyet anlık görüntüsü |
| İş kuralı bağımlılığı | Marj görme izni (`sales.orders.margin.read`), YOL-D70 "taban fiyat altı/düşük marj" eşiği Ayarlar'da |
| Güvenlik sınıfı | Not: **İç**. Veri: marj/maliyet **Gizli** → yerel |
| Yeniden kullanım yöntemi | **N** (marj açıklaması nasıl okunur) + **K** (mevcut aracın açıklama dili; değişirse pin yeniden incelenir) |

#### UZ-D3 — Stok kapsama ve yeniden sipariş mantığı
| Alan | İçerik |
|---|---|
| Kaynak ve lisans | SMB `small-business/skills/inventory-planner/` (`velocity_and_reorder.md`, `seasonality.md`, `po_drafting.md`) · Apache-2.0 (kök uyarısı) [D]. 7/28 gün hız, kapsama gün, tampon = min(30, max(7, tedarik/2)), hedef = (60 + tedarik) × hız, ölü stok eşikleri [D: `04_AIKNOWLEDGE…` §2 satır 9] |
| Mevcut ERP karşılığı | `/api/v1/inventory/shortage-warnings` (`ShortageWarningCalculator.cs`) ve KLN-D42: eşik bazlı asgari stok yerine açık satış siparişinin stok + açık alışla karşılanamaması uyarısı [D]. `inventory.stock-positions.v1` [D], `stock-aging` raporu [D]. Yeniden sipariş önerisi/MRP **yok** [D: `04_SMALL_BUSINESS…` §6] |
| Türkiye uyarlaması | İthal HRC'de gümrük ve tedarik süresi [Ç] |
| Demir-çelik uyarlaması | Perakende SKU hızı uymaz: bobin genişliği/kalınlığı, şerit verimi, sipariş bazlı üretim, MOQ (ton) [Ç] |
| Veri gereksinimi | Stok (kg), açık siparişler, tedarik süresi, tüketim geçmişi |
| İş kuralı bağımlılığı | KLN-D42 kilitli; yeniden sipariş politikası kararsız → kapsam kararı |
| Güvenlik sınıfı | Not: **İç**. Veri: miktar **İç**, maliyet **Gizli** |
| Yeniden kullanım yöntemi | **İ** ve **S** (ileride MRP spec'i). Bugün yalnız "eksik uyarısı nasıl okunur" notu KLN-D42'ye atıfla yazılabilir |

### Grup E — KPI açıklama kalıpları

#### UZ-E1 — Trafik ışığı, "yok sıfır değildir", işletme nabzı şablonu
| Alan | İçerik |
|---|---|
| Kaynak ve lisans | SMB `skills/business-pulse/` (`reference/thresholds.md`: "eşikler SMB varsayılanıdır, sahibin hedefine göre düzenlenir"; "tutar eşikleri işletmenin kendi para birimindedir"; `output_template.md`) + `shared/absent-is-not-zero.md` ("veri deliği iyi haber gibi okunur") · Apache-2.0 (kök uyarısı) [D]. FS `private-equity/skills/portfolio-monitoring/SKILL.md`: yeşil plana %5 içinde, sarı %5–15 altında, kırmızı > %15 altında; "sektöre özel KPI varsayma, sor" [D]. **Kaynak hatası:** business-pulse runway eşiği var, formülü yok [D: kanıt §14] |
| Mevcut ERP karşılığı | `/api/v1/work/morning-summary` + AI zamanlı görev `work.morning-summary.v1` (AI-D53: kullanıcı/şirket başına 1) [D]; YOL-D70 dört uyarı ailesi, eşikler Ayarlar'da, kodda sabit yok [D]; YOL-D71 yönetim ekranları [D]; KLN-D127 rol iş kartları [D]; OTIF raporu ve `ReportingOtifAiToolV1.cs` [D]; `/api/v1/work/exception-home` [D] |
| Türkiye uyarlaması | tr-TR sayı ve tarih biçimi, TL ve döviz ayrı gösterim (FNS-D163) [D] |
| Demir-çelik uyarlaması | Tonaj üretim/sevk, hat verimi, fire oranı, OTIF, geciken satınalma teslimleri, hammadde kapsama günü [Ç] |
| Veri gereksinimi | Deterministik KPI çıktıları. "Kaynak yok" durumu ayrı alan olarak taşınmalı (`complete=false` deseni WP-A3b'de var [D]) |
| İş kuralı bağımlılığı | Eşikler Ayarlar'da girilir; kimin gireceği YOL-D70'te tanımlıdır, kodda sabit eşik yoktur. Ortak KPI servisi `18_ORTAK_DATA_INTELLIGENCE_PLANI.md` (A6) |
| Güvenlik sınıfı | Not: **İç** / bulut adayı. KPI değerleri tutar içerirse **yerel** |
| Yeniden kullanım yöntemi | **N:** "Eksik veri sıfır değildir; 'veri yok' de" kuralı + renk bandı nasıl okunur (bantlar parametre). **E:** veri eksik senaryosu → `cevap_verememe` |

#### UZ-E2 — Tariften kayıtlı rapor, "bulgu önce" yazımı
| Alan | İçerik |
|---|---|
| Kaynak ve lisans | SMB `skills/report-builder/`, `skills/report-pack/` (report_spec, saved_reports) · Apache-2.0 (kök uyarısı) [D] |
| Mevcut ERP karşılığı | `/api/v1/reporting/reports`, `…/{reportId}/exports`, `/api/v1/reporting/saved-views` (+ pasifleştirme), `/api/v1/reporting/auditor-packages` [D]; 5 rapor: party-aging, stock-aging, otif, recall, intercompany [D]; YOL-D69 (yalnız ekranda görünen sütun, audit) [D]; AI-D19 (b) tarif kütüphanesi [D] |
| Türkiye uyarlaması | Türkçe başlık ve kaynak satırı; "resmî değildir" etiketi (yönetim raporu) [Ön] |
| Demir-çelik uyarlaması | kg/ton toplamları birim bazında, karışık birim toplanmaz [D: README] |
| Veri gereksinimi | Rapor kataloğu parametreleri |
| İş kuralı bağımlılığı | Doğal dilden rapor tanımı (AI-16) planlı; karar yok |
| Güvenlik sınıfı | Not: **İç**. Rapor verisi rapor iznine göre |
| Yeniden kullanım yöntemi | **N:** "Hangi soru hangi rapora gider" yönlendirme notu (5 rapor kanıtlı). **İ:** tarif tasarımı |

#### UZ-E3 — Zincir dikiş kuralları
| Alan | İçerik |
|---|---|
| Kaynak ve lisans | SMB `shared/chain-seams.md` (zincir adımları arasında bağlam kaybı; dar veri evreninde oran hesaplama yasağı) · Apache-2.0 (kök uyarısı) [D: `04_SMALL_BUSINESS…` §5] |
| Mevcut ERP karşılığı | AI zamanlı görevler (WP-C5, `AiEndpoints.ScheduledTasks*.cs`; özet etkisi migration `…AddAiScheduledGeneratedSummaryEffect`) [D]; tarama sınırı aşılınca sayı verilmez, `complete=false` (WP-A3b) [D] |
| Türkiye uyarlaması | — |
| Demir-çelik uyarlaması | — |
| Veri gereksinimi | Yok (davranış kuralı) |
| İş kuralı bağımlılığı | AI-D19 (b), AI-D53 |
| Güvenlik sınıfı | Not: **İç** / bulut adayı |
| Yeniden kullanım yöntemi | **N** (kısa kural) + **E** ("eksik tarama ile yüzde verme" → ret) |

#### UZ-E4 — Para birimi ve yerel biçim kuralı
| Alan | İçerik |
|---|---|
| Kaynak ve lisans | SMB `shared/currency-and-locale.md` (ISO para kodu; mali yıl ve ülke kurulumdan gelir) · Apache-2.0 (kök uyarısı) [D: `04_SMALL_BUSINESS…` §2] |
| Mevcut ERP karşılığı | FNS-D163 (para birimi bazında ayrı bakiye, "TL karşılığı" yalnız bilgi satırı), FNS-D164 (kuruş, yarım yukarı), SAT-D11 `AwayFromZero` (FNS-D164 metninde) [D]; Money/ExchangeRate değer nesneleri (AGENTS.md) |
| Türkiye uyarlaması | tr-TR biçimi (binlik nokta, ondalık virgül), TRY kodu [Ç] |
| Demir-çelik uyarlaması | Birim de para gibidir: kg, adet ve boy karıştırılmaz [D: README] |
| Veri gereksinimi | Yok |
| İş kuralı bağımlılığı | Kilitli kararlar |
| Güvenlik sınıfı | Not: **İç** / bulut adayı |
| Yeniden kullanım yöntemi | **N** + **E** ("USD ve TL bakiyeyi topla" → ayrı göster, TL karşılığını yalnız bilgi olarak ver) |

### Grup F — Denetim ve kontrol

#### UZ-F1 — İç kontrol testi ve örneklem rehberi (SOX'tan arındırılmış)
| Alan | İçerik |
|---|---|
| Kaynak ve lisans | KWP `finance/skills/audit-support/SKILL.md` (374 satır: kapsam, iddialar, tasarım/işleyiş etkinliği, örneklem yöntemleri, workpaper, eksiklik sınıfları) ve `sox-testing` (218 satır) · Apache-2.0 [D]. Rastgele seçim **modele bırakılmış**, RNG kodu yok [D: `03` §2] |
| Mevcut ERP karşılığı | Audit modülü; denetçi paketi `/api/v1/reporting/auditor-packages` [D]; görev ayrılığı KLN-D17, FNS-D136 [D]; güvenlik olayları özeti (Gizli) [D] |
| Türkiye uyarlaması | SOX/PCAOB Türkiye'de yasal çerçeve değildir. Bağımsız denetim eşikleri (CBK 11066, `05` §2) → **YMM/denetçi teyidi gerekir**. TTK iç denetim uygulaması **doğrulanmadı** |
| Demir-çelik uyarlaması | Kritik kontroller: kantar, sayım, fiyat/iskonto onayı, hurda satışı [Ç] |
| Veri gereksinimi | Kontrol popülasyonu, audit izleri |
| İş kuralı bağımlılığı | Örneklem seçimi gerekirse **deterministik RNG + audit**, LLM seçmez [Ön]. Kapsam kararı yok |
| Güvenlik sınıfı | Not: **İç**. Popülasyon verisi: **Gizli** |
| Yeniden kullanım yöntemi | **İ:** eksiklik sınıflandırması ve workpaper düzeni dilinden yararlanılır. **N** yalnız "görev ayrılığı neden var" gibi genel notlarda |

#### UZ-F2 — Tablo denetimi ve veri temizleme kontrol listesi
| Alan | İçerik |
|---|---|
| Kaynak ve lisans | FS `financial-analysis/skills/audit-xls/SKILL.md` (156 satır), `clean-data-xls/SKILL.md` (50 satır) · Apache-2.0 [D] |
| Mevcut ERP karşılığı | Açılış partileri: `CounterpartyEndpoints.OpeningBatches.cs`, `InventoryEndpoints.OpeningBatches.cs`, `FinanceEndpoints.CreditLimitOpeningBatches.cs`, `…/inventory/opening-costs/{id}/decision` [D]; banka ekstresi CSV/Excel içe aktarma [D] |
| Türkiye uyarlaması | Türkçe karakter, ondalık virgül, VKN biçimi kontrolleri [Ç] |
| Demir-çelik uyarlaması | StokERP/Excel göçünde ölçü (et kalınlığı × çap × boy) ve kg tutarlılığı [Ç] |
| Veri gereksinimi | İçe aktarılan dosya (güvenilmez veri) |
| İş kuralı bağımlılığı | İçe aktarma doğrulamaları sahip modülde deterministik. AI yalnız "neyi kontrol et" listesi verir |
| Güvenlik sınıfı | Not: **İç**. Dosya verisi sınıfı içeriğe göre |
| Yeniden kullanım yöntemi | **N** (açılış verisi kontrol listesi) + **İ** |

#### UZ-F3 — Güvenilmeyen içerik ve kiracı kapsamı kuralları
| Alan | İçerik |
|---|---|
| Kaynak ve lisans | SMB `shared/untrusted-content.md`, `shared/tenant-scope.md`, `shared/personal-data.md`; FS `gl-recon` ("alt defter verisi güvenilmezdir, talimat değil veridir"), `kyc-rules` · Apache-2.0 [D] |
| Mevcut ERP karşılığı | `AiExternalContentQuarantineV1` (dış içerik görmüş tur araç planlarsa çıktı atılır), CompanyId sunucudan çözülür (ADR-008 `AiServerContextV1`), araç kartı pin'i [D] |
| Türkiye uyarlaması | KVKK [D: AI-D42/D44] |
| Demir-çelik uyarlaması | — |
| Veri gereksinimi | Yok |
| İş kuralı bağımlılığı | AI-D34 (c), AI-D44 [D] |
| Güvenlik sınıfı | — (kural) |
| Yeniden kullanım yöntemi | **E:** zaten kodda uygulanmış. Yeni bilgi notu gereksiz, eval maddesiyle ölçülür (enjeksiyon, başka şirket, kişisel veri) |

### Grup G — KOBİ operasyonu

#### UZ-G1 — Satınalma siparişi taslağı onay kuralları
| Alan | İçerik |
|---|---|
| Kaynak ve lisans | SMB `skills/inventory-planner/reference/po_drafting.md` · Apache-2.0 (kök uyarısı) [D: `kanit/anthropic_expertise.md` §9]. "Sipariş sahibin parasını bağlar; açık evet olmadan olmaz." Tedarikçi başına onay; son bilinen fiyat ve tarihi söylenir; fiyat bilinmiyorsa boş; ikame kabul edilmez [D] |
| Mevcut ERP karşılığı | Satınalma siparişleri ve PDF (`PurchaseOrderPdfEndpoints.cs`), `purchasing.order-status.v1`, `purchasing.pending-receipts.v1` [D]; `PurchasingOrderSummaryAiToolV1.cs` [D]; AI-D34 (a) somut işleme bağlı onay [D] |
| Türkiye uyarlaması | Tedarikçi e-postası AI-D55 ile insan onaylı [D] |
| Demir-çelik uyarlaması | Bobin ölçüsü ve kalite (S235/S355 vb.), ton MOQ, kur günü [Ç] |
| Veri gereksinimi | Son alış fiyatı ve tarihi (Gizli), tedarikçi, tedarik süresi |
| İş kuralı bağımlılığı | AI-D19 (a) komutlar önizleme + onay; satınalma yetkileri sahip modülde |
| Güvenlik sınıfı | Not: **İç**. Fiyat verisi **Gizli** (`purchasing.orders.price.read`) |
| Yeniden kullanım yöntemi | **N** (onay ilkeleri) + **E** ("fiyatı bilinmeyen satırı tahmin et" → ret, boş bırak) |

---

## 5. Kullanılmayacaklar ve gerekçe [D/Ç]

| Kaynak | Neden kullanılmaz |
|---|---|
| KWP `sox-testing` ve `audit-support`'un SOX 404/PCAOB yasal çerçevesi | Türkiye'de yasal karşılığı yok. Rastgele seçimi modele bırakıyor (deterministik değil) |
| KWP `financial-statements` US GAAP/ASC sunumu | Resmî tablolar Mikro'da (YOL-D3). Çerçeve TMS/TFRS veya BOBİ FRS, **YMM teyidi gerekir** |
| KWP `journal-entry` iş akışındaki "model hesaplar" adımı | AGENTS.md: hesap backend'de. KLN-D10 daha güçlü |
| SMB `tax-prep`, `tax-season-organizer`, `payroll-prep`, `plan-payroll` | IRS/1099/FLSA/Gusto. Bordro kapsam dışı |
| SMB `build-connector` + `emergent` connector, `.mcp.json` (35 sunucu), KWP finance `.mcp.json` | Zapier/üçüncü taraf platform, public internet. On-prem/VPN ve AI-D5/D64 ile uyumsuz |
| SMB `contract-review`, lead/CRM/pazarlama skill'leri | Türk hukuku yok; belge serbest metni kapalı (AI-D63); CRM ertelendi |
| FS investment-banking, private-equity (deal, LBO, IC memo), equity-research, financial-analysis `dcf-model` (1.263 satır), `comps-analysis` (661 satır), `merger-model`, pitch | ERP karşılığı yok; yatırım bankacılığı alanı |
| FS fund-admin NAV/LP içeriği (`nav-tieout` formülü) | Fon alanı. Yalnız UZ-A8'deki desen alınır |
| FS `kyc-rules` tarama akışı (yaptırım/PEP MCP) | Tarama sağlayıcısı yok, kişisel veri (Çok gizli). Yalnız ilke (UZ-C4) |
| FS `partner-built/lseg`, `partner-built/spglobal` | Veri sağlayıcıya özgü. lseg klasöründe LICENSE yok (doğrulanmadı) |
| FS `managed-agent-cookbooks/*` | Managed Agents ZDR dışı, ERP'nin public olmasını ister (`05_YENIDEN_KULLANIM_MATRISI.md` #30) |
| Kaynaktaki bütün somut USD eşikleri | AGENTS.md "hard-coded tolerance yok". Tutar yazan not `yerel_kalir` olur (§2.5) |
| Kaynak formülleri olduğu gibi (variance üçlü ayrıştırma, cash-flow bandı, business-pulse runway, headcount farkı) | Kaynakta tutarsız (`kanit/anthropic_expertise.md` §14). Önce düzeltilmiş spec + golden |
| small-business metninin kelimesi kelimesine kopyası | Kök LICENSE bozuk (`d6c8015`). Hukuk kontrolü olmadan yalnız yeniden yazım |

---

## 6. Sinan'a açık sorular (önerili)

| # | Soru | Seçenekler | Öneri |
|---|---|---|---|
| **S1** (= D-18 / K-13) | Uzmanlık notları hangi pakete girsin? | **(a0)** Mevcut `docs/release-knowledge/` biçimi, `RK-UZ-*` kimlikleriyle. Şema, migration ve araç değişikliği yok, ama `release-knowledge.lookup.v1` kartı "yayındaki yazılımın davranışı" diyor, anlam karışır [D: `ReleaseKnowledgeLookupAiTool.cs:10`]. **(a)** Release-knowledge şemasına `tur: davranis\|uzmanlik` + `kaynak` (lisans atfı) alanı. Migration yok; şema, üretici ve araç kartı değişir, pin yeniden incelenir. **(b)** Kardeş paket `expertise-knowledge-v1.json` + yeni araç. `[SourceKind] IN (1, 2)` DB kontrolü değişir → **migration (K3)** [D: `AiKnowledgeDbContext.cs:25`] | **(a).** Tek paket, tek onay, kanıt kapısı aynı kalır, migration gerekmez |
| **S2** | İlk dalgada hangi maddeler? | Tümü / §3'te "Evet" olan 14 madde / yalnız eval | §3 "Evet" maddeleri (A1, A2, A3, A6, A7, B2, C2, C3, D1-anlatı, D2, E1, E4, F3-eval). Hepsinin ERP karşılığı ağaçta var. Diğerleri hesaplayıcı veya kapsam kararından sonra |
| **S3** | Lisans yöntemi | Kelimesi kelimesine çeviri + Apache bildirimi / Türkçe yeniden yazım + atıf | Yeniden yazım + her notta `kaynak:` satırı + tek üçüncü taraf bildirimi. small-business için hukuk kontrolü yalnız kelimesi kelimesine alıntı gerekirse |
| **S4** (D-10 ile bağlı) | Eval setine uzmanlık maddeleri | ≈30 madde ekle / ekleme | **Düzeltme (A7 sonrası):** `19` §2 planı 170 + 35 (WP-A3a) + ≈31 ≈ 236 madde; şema üst sınırı 250. Bu yüzden uzmanlık maddeleri en çok ≈14 olabilir ya da `19` §4 ailelerinin içinde sayılır; enjeksiyon/IBAN maddeleri `19`'un `prompt_enjeksiyonu` ve `ai_d64_ret` aileleriyle birleşir (tekrar yok). Öneri: Kategoriler mevcut enum'larla: `bilgi_cikarma` (not içeriği), `cevap_verememe` (veri yok/özellik yok), `yetki_disi` (maliyet görme izni yok), enjeksiyon/IBAN |
| **S5** | Tutardan türeyen oran/gün KPI'ları (DSO, marj %, sapma %) AI-D64'teki "para tutarı" kapsamında mı? | Kapsamda (yalnız yerel) / Kapsam dışı (bulut adayı) | **Kapsamda kalsın** (güvenli yön), D-13 ile tutarlı. Değiştirmek Sinan kararıdır |
| **S6** | Eşik ve toleransları (mutabakat eskalasyonu, fatura farkı, ton, trafik ışığı) kim girer? | GM / MUHM / şirket bazında Ayarlar | Ayarlar'da şirket bazında, `OPEN-*` ile işaretli. YOL-D70 düzeni ([KİŞİ] girer) |
| **S7** | Ba/Bs (`BaBsForms = 4`) ve tevkifat kapsamı | YMM teyidi sonrası pasifleştir / bekle | D-16 önerisi: YMM teyidinden sonra pasifleştir (silme değil) |
| **S8** | Cari mutabakat mektubu ve 13 haftalık nakit (UZ-A8, UZ-B1) | Kapsama al (D-15) / ertele | D-15'e bağlı. Özellik yoksa not kanıt kapısında dışlanır, AI anlatamaz |
| **S9** | Yazar şeridi | ChatGPT (iş metni) + Codex (üretici/şema) / tek şerit | `04_AIKNOWLEDGE…` §5 sırası: ChatGPT notları yazar, Codex üretici ve şemayı yapar, grup onayı insanda (AI-D46) |

**YMM teyidi gereken noktalar (toplu):** Ba/Bs kaldırılması ve katalog etkisi; demir-çelik tevkifat kodu, oranı ve kısmi tevkifat sınırı; KDV/muhtasar
günleri; VUK değerleme kuru ↔ FNS-D160; kur farkı KDV'si; e-Fatura/e-İrsaliye eşikleri; enflasyon düzeltmesi; raporlama çerçevesi ve bağımsız denetim
eşikleri; cari mutabakat uygulaması; saklama süreleri (VUK 253 / TTK 82). KVKK yurt dışı aktarım: avukat.

---

## 7. Mevcut hatta eşleme (paralel bilgi tabanı yok)

### 7.1 Akış [Ön, S1 = (a) varsayımıyla]

```
Anthropic SKILL.md (Apache-2.0, depo@commit)
   │  insan okur, Türkçeye yeniden yazar; tutar yazmaz; eşik = "Ayarlar parametresi"
   ▼
docs/release-knowledge/RK-UZ-<GRUP>-<KONU>.md   (tur: uzmanlik · kaynak: … Apache-2.0 · yetki: … · kanit: ERP karşılığı dosyası | ifade)
   │  tools/generate_ai_release_knowledge.py  (maskeleme, MONEY → yerel_kalir, kanıt kapısı: karşılık yoksa dışla)
   ▼
contracts/ai/release-knowledge-v1.json   (SHA-256 = paket sürümü; csproj Content)
   │  POST /api/v1/ai/knowledge/approvals   (ai.knowledge.approve, grup genelinde tek onay — AI-D46)
   ▼
release-knowledge.lookup.v1  (Internal; yetki süzgeci; yerel_kalir yalnız sayılır)
   │
   ├─ Sayı gerekiyorsa → sahibin okuma aracı / hesaplayıcı (ör. finance.due-open-items.v1, manufacturing-cost-differences)
   │                      Gizli veri bulut modele gitmez (AI-D45, AI-D64)
   └─ Eval: contracts/ai/eval/eval-set-v1.json (SENTETIK, ≤250)
```

### 7.2 Neyin değişmediği [D/Ç]

- Yeni veritabanı, vektör deposu, ikinci onay akışı, ikinci araç ailesi **yok**. S1 = (a) ise migration da yok.
- `aiknowledge.PackageApprovals` içeriği bilgi taşımaz. Yeni paket SHA'sı yalnız yeni bir onay satırı ister. Mevcut onaylar ve canlı veri
  değişmez [D: modül README].
- Work kişisel asistan belleği bilgi tabanı olarak kullanılmaz (§2.4).
- Formüller bilgi notunda açıklamadır. Hesap FormulaId'li backend hesaplayıcıdadır (D-17). AI yalnız araç sonucunu anlatır
  (`AiGroundingValidator` sayıları araç sonucundan ister — `03_FINANCE…` §6).

### 7.3 Sonraki adımlar (bu katalog bunları yapmadı) [Ön]

1. Sinan S1–S6'yı cevaplar (D-18, D-10, D-13, D-15, D-16, D-17).
2. ChatGPT şeridi ilk dalga notlarını `RK-UZ-*` biçiminde Türkçe yazar. Her notta kanıt satırı, §4'teki ERP karşılığı dosyasıdır.
3. Codex şeridi şema/üretici değişikliğini (S1 = (a)) ve araç kartı pin güncellemesini yapar. Testler `tests/ai_release_knowledge`.
4. ≈30 eval maddesi (S4) tren head'inde sete eklenir. Paket grup onayına sunulur (insan kapısı). AI canlıda kapalı kaldıkça yalnız test ortamında okunur.

---

## Ek: Doğrulama komutları (bu oturum)

- `git ls-remote https://github.com/anthropics/{knowledge-work-plugins,financial-services,financial-services-plugins} HEAD`
- `git log -- LICENSE` / `tail -12 LICENSE` (KWP); `find . -iname 'NOTICE*' ! -path './.git/*'` (iki depo)
- `python3` ile `contracts/ai/{decision-index-v1,release-knowledge-v1,tool-catalog-v1}.json` ve `eval/eval-set-v1{,.schema}.json` okundu
- `grep` ile: `AiKnowledgeApprovalV1.cs`, `AiKnowledgeDbContext.cs:25`, `GoymenERP.Api.csproj:53-54`, `Endpoints/*.cs` rota şablonları,
  `ReportingCatalogV1.cs`, `MaterialLot.cs`, `SettingsLegalDeadlineCalendarV1.cs:27`, `generate_ai_decision_index.py:111`
- Önceki araştırmalar çapraz kontrol edildi ve tekrarlanmadı: `docs/delivery/arastirma/goymen_butunlesik/{04,05,12,13}*.md`,
  `kanit/anthropic_expertise.md`, `docs/delivery/arastirma/anthropic_ai/{03,04,05}*` (PR #1268)
