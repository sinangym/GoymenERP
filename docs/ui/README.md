# Göymen ERP UI referans kataloğu

Bu dizin, daha önce kararlaştırılmış Göymen ERP ekranlarını yeniden tasarlamak için değil; dağınık görsel, prototip ve karar kaynaklarını izlenebilir bir geliştirme girdisine dönüştürmek için oluşturulmuştur.

Katalog `main` dalındaki `docs/master/GOYMEN_ERP_MASTER_RAPOR_V3.md` dosyasını değiştirmez. Görsel veya HTML prototip; yetki, CompanyId izolasyonu, hesap, formül, audit, onay ya da iş kuralı kaynağı değildir. Çelişki halinde repo karar hiyerarşisi uygulanır.

## Başlangıç durumu

- Katalog tabanı: `main@908bbfd5083debfabbe660d45b7ec99fa6d1b9d6`
- Envanter tarihi: 27 Ağustos 2026
- Repo görünürlüğü doğrulaması: 27 Ağustos 2026'da `PRIVATE`; depo bugün **public**. Sinan 10 Aralık 2026'da bu katalogdaki varlıkların public olarak kalabileceğine karar verdi (`PUBLIC_OK`; Issue #1189, yorum 7579722274, K-12).
- Kod kapsamı: yok; bu paket yalnız `docs/ui` içeriğidir.
- ERP-000E ve ERP-000F kapsamı: bu dala karıştırılmamıştır.
- Güncel kapsam: 72 kaynak kayıt, 159 kanonik ekran, 77 özgün görsel, 5 HTML prototip ve 101 hash doğrulamalı repo varlığı.

## Klasörler

| Yol | Amaç |
|---|---|
| `UI_DESIGN_SYSTEM.md` | Ortak kabuk, renk, yoğunluk, AI, responsive ve durum standardı |
| `SCREEN_CATALOG.md` | İnsan tarafından okunabilir ekran ve kanıt özeti |
| `SCREEN_CATALOG.csv` | Kaynak ekran–kanonik ekran uzlaştırma kayıtları |
| `CANONICAL_SCREEN_STATUS.csv` | Repo Master’daki 159 kanonik ekranın referans kapsama durumu |
| `SOURCE_RECONCILIATION.md` | Kimlik, sürüm, kilit ve kaynak çatışmaları |
| `SOURCE_MANIFEST.csv` | Alınan veya bilinçli olarak alınmayan ana kaynakların hash kaydı |
| `ASSET_MANIFEST.csv` | Repo içine taşınan her görsel, prototip ve kaynak dosyanın hash kaydı |
| `screens/` | Kaynak ekran başına makine-okunur ekran kartı |
| `assets/original/` | Dönüştürülmeden alınmış ekran görselleri |
| `prototypes/` | Salt referans olarak saklanan interaktif HTML’ler |
| `sources/` | UI’ye doğrudan dayanak olan seçilmiş PDF, DOCX ve Markdown kaynakları |

## Statü sözlüğü

| Statü | Anlamı |
|---|---|
| `LOCKED_VISUAL` | Kaynak belgesinde kilitli olduğu açıkça yazan ve görseli bulunan ekran |
| `DESIGNED_FINAL_QA` | Tasarlanmış; küçük alan/kolon düzeltmeleri için kullanıcı kabulü gereken ekran |
| `DESIGNED_NOT_LOCKED` | Görsel veya prototip mevcut; kaynak statüsü henüz kilit değil |
| `DECISION_ONLY_REFERENCE_MISSING` | İşlev/UI kararları var; doğrudan görsel veya prototip referansı bulunamadı |
| `PROTOTYPE_REFERENCE` | HTML’de çalışan referans var; production uygulaması değildir |
| `HISTORICAL_REFERENCE` | Daha güncel kaynağı geçersiz kılamayan tarihsel referans |
| `UNMAPPED_LEGACY` | Kaynak kimliği var; kanonik kimliğe güvenli eşleme henüz yok |

Eşleme statülerinin yönü kaynak kayıttan repo kanonik ekranına doğrudur:

- `EXACT`: işlevsel 1:1 referans; kaynak ve kanonik kimliğin aynı olduğu anlamına gelmez.
- `SPLIT`: tek kaynak kayıt birden fazla kanonik hedefe ayrılır.
- `MERGE`: birden fazla kaynak kayıt aynı kanonik hedefte birleşir; satırdaki statü baskın ilişkidir.
- `EMBEDDED_COMPONENT`: kaynak ekran kanonik ekranın sekmesi, drawer’ı veya workspace’idir.
- `CANDIDATE_*` ve `UNRESOLVED`: eşleme henüz uygulama kaynağı olacak kesinlikte değildir.

`related_reference_ids` yalnız dış-domain bağlantısını; `conditional_workspace_ids` ise yalnız belirli bir kullanıcı eyleminde açılan workspace’i gösterir. Bu alanlar doğrudan kanonik eşleme veya ekran sahipliği üretmez.

## Kabul edilen UI uzlaştırma kararları

`UI-MAP-*` kayıtları bu katalog içindeki kaynak–ekran topolojisini kesinleştirir; repo Master, iş kuralı veya domain Karar Sicili yerine geçmez.

| Karar | Sonuç |
|---|---|
| `UI-MAP-001` | Repo Master kimlikleri kanonik; eski Master DOCX S/P kodları yalnız `source_id` |
| `UI-MAP-002` | Kaynak S-12, S-04 içindeki Revizyon & Geçmiş sekmesi; S-10 yalnız koşullu düzeltme/iptal workspace’i |
| `UI-MAP-003` | Cari route kayıtları yeni ID değildir; C-01…C-11’e bağlanır, C-12 referansı eksiktir |
| `UI-MAP-004` | İrsaliye/Fatura SDH/SDW/PDH/PDW kodları kaynak alias’ı; kanonik hedefler S/P/L/B ailesidir; statü kilitli değildir |
| `UI-MAP-005` | Finans v3 işlevsel taban, v4 kullanıcı kolaylığı/navigasyon/AI deltasıdır |
| `UI-MAP-006` | Yeni görsel sırası: Sistem Yönetimi → Belgeler → Stok & Tahsis → Üretim → Finans eksikleri → Raporlar |

## Kaynak kullanma kuralı

Bir ekran uygulanmadan önce aşağıdaki zincir birlikte okunmalıdır:

1. Repo Master’daki kanonik ekran ve değişmez ilkeler.
2. İlgili DEC/ADR/feature/acceptance/formül kaynağı.
3. Bu katalogdaki ekran kartı ve uzlaştırma durumu.
4. Hash’i kayıtlı özgün görsel veya prototip.

Kimlik veya iş kuralı çelişkisi varsa tahmin yapılmaz; `UNRESOLVED` bırakılır ve Karar Sicili/ADR ile çözülür.

## Prototip güvenlik sınırı

HTML prototipleri çevrimdışı ve self-contained olsa da gerçek backend, kimlik, yetki, CompanyId, audit, AI servisi veya kalıcı kayıt içermez. Bazı prototiplerde `innerHTML`, inline event handler ve sentetik şirket/iletişim/veri örnekleri vardır. Bunlar üretim React koduna kopyalanmaz; yalnız bilgi mimarisi ve etkileşim referansı olarak kullanılır.

Bu varlıkların bir kısmı ilk envanterde “Şirket İçi Kullanım” olarak işaretlenmişti. Depo public olduğundan Sinan 10 Aralık 2026'da varlıkları “public-OK” saydı (Issue #1189, yorum 7579722274, K-12). `ASSET_MANIFEST.csv`'deki `classification` değeri bu yüzden `PUBLIC_OK`'tir. Bu karar yalnız mevcut katalog varlıklarını kapsar: bu dizine eklenecek yeni görsel veya prototip gerçek şirket, cari, kişi, tutar ya da gizli bilgi taşımaz ve eklenmeden önce bu açıdan kontrol edilir.

## Değişiklik yönetimi

- Özgün varlıklar yerinde düzenlenmez; yeni sürüm yeni dosya ve yeni hash ile eklenir.
- Bir kaynak başka bir kaynağın yerini alıyorsa karar/supersedes kaydı olmadan “daha yeni” diye üstün sayılmaz.
- Ekran kartındaki kanonik eşleme değişikliği review gerektirir.
- Eksik görsel ancak mevcut kararlarla oluşturulup kullanıcı onayı aldıktan sonra `LOCKED_VISUAL` olabilir.
- Kodlama PR’ı, referans dosyasını üretim davranışı sanmamalıdır; acceptance ve güvenlik kapıları ayrıca geçilir.

## Otomatik golden doğrulama

Katalog bütünlüğü yalnız Python standard library kullanan aşağıdaki komutla yerelde
doğrulanır:

```powershell
python tools/validate_ui_catalog.py
```

Windows'ta `python` PATH'te değilse komutlarda `python` yerine `py -3` kullanılır;
örneğin `py -3 tools/validate_ui_catalog.py`.

Negatif fixture testleri ayrıca çalıştırılabilir:

```powershell
python -m unittest discover --start-directory tests/ui_catalog_validator --pattern "test_*.py" --verbose
```

Doğrulayıcı; 72 kaynak kayıt, 159 kanonik ekran, 72/72 ekran kartı, 77
`ORIGINAL_ASSET`, 5 referans prototip ve 19 `SELECTED_SOURCE` golden sayılarını denetler.
`record_id` ve kart yollarının benzersizliğini; katalog ile kart frontmatter alanlarının
eşitliğini; kanonik ekran ve conditional workspace referanslarını; yalnız
`SOURCE_RECONCILIATION.md` içindeki exact `## 8. Karara bağlanan altı uzlaştırma`
bölümünün özet tablosunda bulunan `UI-MAP-001…006` karar setini; kanonik
`reference_records` ters eşlemesini ve manifestteki bütün dosyaların yol, byte boyutu ve
SHA-256 değerlerini doğrular. Katalogdaki her `primary_reference` mevcut ve
manifestlenmiş; `docs/ui/sources` altındaki bütün dosyalar `SELECTED_SOURCE` olarak
birebir kayıtlı olmalıdır. Manifest yolları exact lexical repo yollarıdır; symlink kabul
edilmez. Üç artifact sınıfı yalnız kendi kökünde bulunabilir: `ORIGINAL_ASSET` için
`docs/ui/assets/original/`, `REFERENCE_PROTOTYPE` için `docs/ui/prototypes/` ve
`SELECTED_SOURCE` için `docs/ui/sources/`. Ekran kartları yalnız `docs/ui/screens/`
altında, `primary_reference` dosyaları ise bu üç izinli varlık kökünden birinde olabilir.

`SOURCE_MANIFEST.csv` bu golden doğrulamanın bilinçli dış sınırıdır: dış kaynak
konteynerlerinin alım/envanter kaydını tutar, repo içine seçilip taşınmış 101 dosyanın
birebir manifesti değildir. Bu dosyadaki `source_container_sha256`, kaynak origin
konteynerinin hash'idir; repo dosyasının byte/hash bütünlüğü için kanıt sayılmaz. Repo
dosyası kanıtı yalnız `ASSET_MANIFEST.csv` içindeki `bytes` ve `sha256` alanlarıdır.

Bu kontrol yalnız `docs/ui` referans paketinin yapısal ve kriptografik bütünlüğünü
kanıtlar. Production UI davranışı, yetki, CompanyId izolasyonu, hesap/formül, audit,
responsive, erişilebilirlik veya kullanıcı kabulü yerine geçmez.
