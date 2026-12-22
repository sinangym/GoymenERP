# AG-064 — Dağıtıcı kurtarma: ölçülen davranış ve çözüm önerisi (22 Aralık 2026)

Dağıtıcı **kapalı kaldı**; `WorkOutboxDispatcher.cs` değişmedi. Senaryolar gerçek SQL Server'da, yalnız sentetik veriyle
`WorkOutboxDispatchSqlServerRelationalAcceptanceTests.Recovery.cs` içinde.

## Bugünkü davranış

| Durum | Davranış | Test (`Recovery_…`) |
|---|---|---|
| Etki yazıldı, teslim kaydı yazılmadan süreç durdu | Olay yeniden teslim edilir. Tek etki, tüketicinin kendi tekrar korumasıyla sağlanır; dağıtıcı tek başına garanti etmez | `an_interruption_after_the_effect…` |
| Aynı olay kaynağa iki kez yazıldı | Tüketiciye bir kez gider | `the_same_event_published_twice…` |
| Tüketici geçici hata verdi | Bekleme süresi dolunca yeniden denenir; sonraki olaylar bekler, sıra korunur | `a_failing_consumer_is_retried…` |
| Bir şirkette hata, zarfında yabancı şirket yazan olay | Öbür şirket sürer; yabancı zarf teslim edilmez | `one_companys_failure…` |
| Deneme hakkı bitti (`Poisoned`) | Kuyruk ilerler; olayın etkisi **oluşmaz**. Tüketici düzelse, süreç yeniden başlasa da kurtarma yolu yok | `a_poisoned_event_releases…` |

## Öneri: yetkili ve kayıtlı "yeniden kuyruğa al"

1. Zehirli teslim kaydına, olay okunurken geçerli olan imleç yazılır: `PreviousPosition` (boş olabilir, en çok 256).
   Kaynak sözleşmesi değişmez: `ReadAfterAsync(PreviousPosition, 1)` aynı olayı geri verir.
2. Komut tek kaydı `Poisoned` durumundan `Failing` durumuna alır. Yeni izin, beklenen sürüm, tekrar anahtarı, zorunlu gerekçe ve denetim
   olayı ister. Toplu işlem yoktur.
3. Dağıtıcı her turda önce yeniden kuyruğa alınmış kayıtları işler: olayı okur, kimliğini ve `PayloadSha256` değerini karşılaştırır, yalnız
   o tüketiciye verir. Kaynağın imleci **değişmez**. Olay bulunamazsa veya içerik farklıysa kayıt `Poisoned` kalır.
4. Her yeniden alma bir deneme hakkı verir; yine hata olursa kayıt tekrar `Poisoned` olur.

Neden imleç geri alınmıyor: sonradan eklenen bir tüketici, geri alınan aralıktaki eski olayları ilk kez görür ve istenmeyen etki üretir.

**Sınır:** kurtarılan olayın etkisi, kendisinden sonraki olaylardan sonra oluşur. Sıraya duyarlı tüketici bunu reddedebilmelidir
(`OutboxPermanentFailureException`).

## Gereken dosyalar (onay gelmeden yazılmaz)

- `Work.Infrastructure/Outbox/WorkOutboxDispatcher.cs`; yeni `Outbox/WorkOutboxRequeueService.cs`
- `Persistence/WorkRows.cs`, `WorkDbContext.cs`, migration + Designer + snapshot (THROW aralığı 52640–52649)
- yeni uç dosyası `WorkEndpoints.OutboxRequeue.cs`
- Ortak (sahibi yazar): `ErpPermissions` + Work izin bildirimi (öneri: `work.outbox.requeue`), OpenAPI, KAPSAM, recovery ve mimari pinleri,
  `tools/relational_inventory/work.txt` (yukarıdaki 5 test)

K3'tür: migration ve yeni izin içerir, iki bağımsız inceleme ister.
