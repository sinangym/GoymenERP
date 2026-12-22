# AG-064 — Dağıtıcı kurtarma: davranış ve yeniden kuyruğa alma (22 Aralık 2026)

Dağıtıcı **kapalı kaldı**. Senaryolar gerçek SQL Server'da, yalnız sentetik veriyle
`WorkOutboxDispatchSqlServerRelationalAcceptanceTests.Recovery.cs` içinde.

## Davranış

| Durum | Davranış | Test (`Recovery_…`) |
|---|---|---|
| Etki yazıldı, teslim kaydı yazılmadan süreç durdu | Olay yeniden teslim edilir. Tek etki, tüketicinin kendi tekrar korumasıyla sağlanır; dağıtıcı tek başına garanti etmez | `an_interruption_after_the_effect…` |
| Aynı olay kaynağa iki kez yazıldı | Tüketiciye bir kez gider | `the_same_event_published_twice…` |
| Tüketici geçici hata verdi | Bekleme süresi dolunca yeniden denenir; sonraki olaylar bekler, sıra korunur | `a_failing_consumer_is_retried…` |
| Bir şirkette hata, zarfında yabancı şirket yazan olay | Öbür şirket sürer; yabancı zarf teslim edilmez | `one_companys_failure…` |
| Deneme hakkı bitti (`Poisoned`) | Kuyruk ilerler; olayın etkisi **oluşmaz**. Tüketici düzelse veya süreç yeniden başlasa da geri gelmez; tek yol yetkili yeniden kuyruğa almadır | `a_poisoned_event_releases…` |

## Çözüm: yetkili ve kayıtlı "yeniden kuyruğa al" (yazıldı; dağıtıcı kapalı)

1. Teslim kaydı, olaydan önceki kaynak konumunu taşır (`PreviousPosition`; ilk olayda boş). Kaynak sözleşmesi değişmedi.
2. Komut tek kaydı `Poisoned` durumundan alır: `work.outbox.requeue` izni, beklenen sürüm (o ana kadarki deneme sayısı), tekrar anahtarı,
   zorunlu gerekçe ve denetim olayı. Toplu işlem yok. Kayıt başka hiçbir yoldan açılamaz (`WorkDbContext` yazma koruması).
3. Dağıtıcı her turda önce bu kayıtları işler: olayı konumundan yeniden okur, kimliğini ve `PayloadSha256` değerini karşılaştırır, yalnız o
   tüketiciye verir. İmleç **değişmez**; sonradan eklenen tüketici eski olayı görmez.
4. Her yeniden alma tek deneme hakkıdır. Hata olursa kayıt yeniden `Poisoned` olur; nedeni yazılır: tüketicinin kodu,
   `payload_mismatch`, `requeue_event_missing`, `requeue_source_failed`, `requeue_not_registered`.
5. Liste: `GET /api/v1/work/outbox/stuck-deliveries` (aynı izin): zehirli ve bekleyen kayıtlar, sayı ve sayfa; olayın içeriği gösterilmez.
   Aynı cevap, tüketicisi olmayan olay türlerini de sayar. Tek tek "abonesiz geçildi" olayları saklanmaz; yalnız ölçümde ve günlüktedir.

**Sınır:** kurtarılan olayın etkisi, kendisinden sonraki olaylardan sonra oluşur. Sıraya duyarlı tüketici bunu reddedebilmelidir
(`OutboxPermanentFailureException`).

`AddWorkOutboxRequeue`: boş iki sütun ve bir kontrol. Down, konum veya bekleyen istek varken **THROW 52640** ile reddeder (forward fix).
Migration hiçbir kalıcı veritabanına uygulanmadı.

## Ortak dosyalarda kalan (sahibi yazar)

- `ErpPermissions` + `WorkPermissionManifestV1`: `work.outbox.requeue` (kimseye verilmez). Ad kataloğa girene kadar iki uç da 503 döner.
- `Program.cs`: `app.MapWorkOutboxRequeueEndpoints();` Bu satır yokken uçlar yayında değildir ve HTTP düzeyinde denenmemiştir.
- OpenAPI, KAPSAM, recovery ve mimari pinleri; `tools/relational_inventory/work.txt` (`Recovery_…` 7 test).

K3'tür: migration ve yeni izin içerir, iki bağımsız inceleme ister.
