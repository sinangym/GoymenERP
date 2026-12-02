# AiKnowledge modülü (WP-A4)

`20261128183443_AddAiScheduledTaskStopOutboxPosition` mevcut `ai.ScheduledTaskEvents` tablosuna
tek rowversion ve şirket/konum indeksi ekler. Yetki kaybı olayı mevcut Work outbox/inbox üzerinden
sahibine gider; ikinci kuyruk veya zamanlayıcı yoktur. Down ilk kilitli adımda saklanan
`stopped-authority` olayı varken **THROW 52369** ile reddeder (forward fix).
Migration yalnız üretildi; gerçek SQL/CI/K3 kabulü bekler, dispatcher veya AI etkinleştirilmez.

Yapay zekâ bilgi paketlerinin (karar dizini, yayındaki sürümün davranış bilgisi) **grup genelinde tek insan onayı**
(AI-D32 "onaylı karar dizini", AI-D46, DALGA_PLANI_v2 A.4). Paketlerin kendisi API içeriğidir (`contracts/ai/*.json`); bu modül
yalnız "bu paket sürümü bu şirkette onaylı mı" kaydını tutar.

| Konu | Değer |
|---|---|
| Şema | `aiknowledge`: `PackageApprovals` grup genelinde (şirket filtresi yok; `OriginCompanyId`/`WithdrawnOriginCompanyId` doğrulanmış istek şirketi, yazma yalnız o şirket bağlamından; Product grup ortak ana veri deseni), `CommandAttempts` istek şirketinde (`CompanyId` + filtre) |
| İzin | `ai.knowledge.approve` — herhangi bir şirkette şirket çapı tutulur, Critical değil (AI-D46), **hiçbir role verilmez** |
| Komutlar | `ai-knowledge.package.approve.v1` (201), `ai-knowledge.approval.withdraw.v1` (200, expected version) |
| Uç noktalar | `GET /api/v1/ai/knowledge/packages`, `POST /api/v1/ai/knowledge/approvals`, `POST /api/v1/ai/knowledge/approvals/{id}/withdrawal` |
| Audit | `ai-knowledge.package.approved.v1`, `ai-knowledge.approval.withdrawn.v1`; varlık `AiKnowledge.GroupPackageApproval`, yükte `scope: group`, olay işlemi yapanın şirketinde |
| Migration | `20261122202208_InitialAiKnowledgeApprovals`; Down onay ya da deneme varken `THROW 52290` (forward fix) |

Kurallar: onay, onaylayanın gördüğü paket baytlarının SHA-256'sına bağlıdır; paketlenen sürüm farklıysa 422
`ai_knowledge_package_changed`. Aynı sürümün ikinci etkin onayı kayıtlı 409 `ai_knowledge_already_approved`. Onay
düzenlenmez/silinmez; geri alma bir sürüm adımıdır (gerekçe zorunlu) ve aynı baytların yeni onayı yeni kayıttır. Araçlar
`IAiKnowledgeApprovalReaderV1` ile okur; okunamazsa `Unavailable` (fail-closed). Modül kurulmamış bir host'ta varsayılan okuyucu
da `Unavailable` döner.

## WP-C1 kalıcı komut defteri

Mevcut bağlam ve bağlantı kullanılır; komut kayıtları ayrı `ai` şemasındadır. `CommandRecords` ve içerik taşımayan
`CommandEvents`, şirket filtresi ve şirket yabancı anahtarı taşır. API yalnız `IAiCommandPersistenceV1` sahiplik portunu
kullanır. Önizleme, bağlam ve komutun parmak izi değişmez; durum bir sürüm ilerlerken olay aynı `SaveChanges` işleminde
yazılır. SQL `rowversion` ve beklenen sürüm birlikte yarışan yazmayı engeller. Yeniden başlatmada mevcut donmuş istek
yüklenir; yürütülüyor/belirsiz sonucu için mevcut sahip komut sorgusu kullanılır, tekrar yürütme yapılmaz.

`20261126175933_AddAiCommandLedger`: EF üretimi, Down kayıt veya olay varken `THROW 52200` ile durur (forward fix).
Silme ve otomatik imha yolu eklenmez. SQL kapalı/okunamazsa komut yürütülmez. Sağlayıcı, araç listesi ve AI bayrakları
bu bağlantıyla açılmaz. Gerçek SQL yarış/geri alma testleri kapanışta koşulacaktır; kaynak/model testleri SQL kanıtı değildir.

## WP-C5 kalıcı görev kaydı

`20261128090056_AddAiScheduledTasks`, mevcut AI bağlamında şirket filtreli `ai.ScheduledTasks`,
`ScheduledTaskCommands`, `ScheduledTaskRuns` ve `ScheduledTaskEvents` tablolarını ekler. EF üretimi snapshot korunur.
Down, dört tablodan herhangi birinde kayıt varken ilk işlemde **THROW 52354** ile reddeder (forward fix); boş tablolar geri alınabilir.
52354 mevcut kaynakta ve 28 Kasım kontrolündeki 11 açık PR farkında kullanılmıyordu.
Görev servisi gerçek yetki, Ayarlar ve Work portları yapılandırılmadan kullanılamaz; DI/API/zamanlayıcı veya AI aktivasyonu yapılmaz.
Gerçek SQL, pinler, CI ve bağımsız K3 kabulü kapanışta ayrıca gerekir.

## C9 / B3 belge taslağı yanıt kanıtı

`20261128124443_AddDocumentAnswerReceiptEvidence` mevcut `ai.AnswerReceipts` tablosunu `Document`
özelliği için genişletir. B3 portu doğrulanmış model deployment bilgisi sağlamadığında bu alan boş bırakılır;
model adı uydurulmaz. `Panel` için model bilgisi, her iki özellik için politika sürümü zorunlu kalır.
İçerik kopyalanmaz; mevcut 90 günlük hash/ayrı kimlik düzeni korunur. Down ilk işlemde **THROW 52314**
ile Document veya eski şemaya sığmayan kanıtı korur; yalnız eski Panel kanıtları geri almaya engel değildir.
52314 kaynakta ve 28 Kasım kontrolündeki 11 açık PR farkında kullanılmıyordu. Gerçek SQL ve K3 kabulü bekler.

### Scheduled summary effect

`20261128212925_AddAiScheduledGeneratedSummaryEffect` widens the native task check from read-only to
read or produce-summary. Existing receipt tables are reused. Down first locks and refuses with
**THROW 52375** while a non-read task remains; no task or receipt is deleted. Migration/model and
real SQL guard sources are in the scheduled-task tests. SQL, full CI and independent K3 remain pending.
