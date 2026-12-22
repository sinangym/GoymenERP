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
   Göçten önce takılmış kayıtta konum yoktur: olay kaynağın başından, bulunana kadar sayfa sayfa aranır
   (`Recovery_a_delivery_poisoned_before_positions…`).
2. Komut tek kaydı `Poisoned` durumundan alır: `work.outbox.requeue` izni, beklenen sürüm (o ana kadarki deneme sayısı), tekrar anahtarı,
   zorunlu gerekçe ve denetim olayı. Toplu işlem yok. Kayıt başka hiçbir yoldan açılamaz (`WorkDbContext` yazma koruması).
3. Dağıtıcı her turda önce bu kayıtları işler: olayı konumundan yeniden okur, kimliğini ve `PayloadSha256` değerini karşılaştırır, yalnız o
   tüketiciye verir. İmleç **değişmez**; sonradan eklenen tüketici eski olayı görmez.
4. Her yeniden alma tek deneme hakkıdır. Hata olursa kayıt yeniden `Poisoned` olur; nedeni yazılır: tüketicinin kodu,
   `payload_mismatch`, `requeue_event_missing`, `requeue_source_failed`, `requeue_not_registered`.
5. Liste: `GET /api/v1/work/outbox/stuck-deliveries` (aynı izin): zehirli ve bekleyen kayıtlar, sayı ve sayfa; olayın içeriği gösterilmez.
   Aynı cevap takip kaydını taşır: tüketicisi olmayan her olay türü için kaç olay bekliyor (`waitingCount`), en eskisi ne zaman oluştu
   (`oldestOccurredAtUtc`). Kaynak başına en çok 1.000 olay okunur; sınırda durursa `isPartial`. Kaynak okunamazsa sayı boştur, sıfır değildir.

## Tüketicisi olmayan olay

| Durum | Sonuç | Test (`Recovery_…`) |
|---|---|---|
| Ayar açık, tüketici yok | Dağıtıcı başlamaz, imleç oynamaz; günlükte hata, sağlık cevabında `Degraded`, listede sayı ve tarih | `an_event_without_a_consumer_waits…` |
| Tüketici sonradan bağlandı | Bekleyenler bir kez işlenir | aynı test |
| Ayar açık, kaynakta bildirilmemiş tür veya sürüm var | Dağıtıcı öncekileri teslim eder ve o olayda durur; imleç ilerlemez, arkasındakiler de bekler. Yalnız o şirketin o kaynağı durur. Günlükte hata, listede tür, sayı ve tarih; durum `BlockedMissingConsumer`. Tüketici bağlanınca hepsi bir kez işlenir | `an_undeclared_event_stops…` |
| Tür, tüketicisiz geçebilenler listesinde | Geçilir ve geri yolu yoktur: teslim kaydı oluşmaz, sonradan bağlanan tüketici görmez | `an_event_the_written_list_let_pass…` |

**Yazılı liste** `WorkOutboxEventsWithoutConsumerV1` dosyasındadır: Stok'un 7 türü ve `identity.permission.changed`. Hepsinin sözleşmesi yayımı
komutun dışında bırakır ve kaynakları bu türleri sorguda süzer. Listedeki türe tüketici bağlanırsa host başlamaz; önce satır silinir.

**Kapı testi** kaynak koddaki her outbox yazımını okur; tür ne bildirilmiş ne de yazılı listedeyse, ya da yazım okunamıyorsa kırmızıdır.
Dağıtıcı açılmadan karar bekleyenler:

- `purchasing.order-line.closed`: sözleşmesi tüketici olarak Stok'u yazar, Stok'ta tüketici yok. Bildirildi; dağıtıcı onunla açılmaz.
- `counterparty.party.merged` ve `counterparty.party.deactivated`: Cari outbox'ının kaynağı yok, dağıtıcı bu olayları hiç görmez.
- Stok kaynağı süzgeçli kaldığı sürece listede olmayan yeni bir Stok türünü çalışma anında dağıtıcı değil, yalnız kapı testi yakalar.

**Durdur → fark et → düzelt → başlat** (gerçek arka plan hizmeti, gerçek Muhasebe tüketicisi, gerçek SQL):
`Three_finance_events_wait_for_their_consumer…`. 3 Finans olayı tüketicisiz bekler, imleç yazılmaz, liste `BlockedMissingConsumer` ve 3 gösterir;
tüketici bağlanıp host yeniden başlayınca 3 kaynak kaydı oluşur; bir başlatma daha 0 ekler.

**Kim fark eder:** `work.outbox.stuck-deliveries` kabuk yeteneği (`/takilan-teslimler`, Work kabuk 1.3), mevcut `work.outbox.requeue` izniyle açılır.
Tek izni bu olan kişinin sayfaya ve `BlockedMissingConsumer` bilgisine ulaştığı HTTP testindedir (`A_holder_of_the_requeue_permission_alone…`).
Ekranın kendisi UX hattındadır; ekranda görünme kanıtı onun testidir.

## Tek mali sonuç (yeniden kuyruğa alma sonrası, gerçek tüketici ve gerçek SQL)

| Olay | Sonuç | Test |
|---|---|---|
| Satış faturası kesinleşti → Muhasebe | 1 kabul, 1 taslak fiş, borç = alacak | `A_requeued_sales_invoice_event…` |
| Finans masraf ödemesi kaydedildi → Muhasebe | 1 kaynak kaydı, aynı tutar, bugün fiş yok; 52625 ve C hattının kuralları birleşince bu test 1 taslak fiş beklemelidir | `A_requeued_finance_event…` |
| Üretim maliyet farkı → Muhasebe | 1 öneri, 1 yevmiye | `A_requeued_event_that_was_already_posted…` |

Muhasebe'nin kendi yayımladığı tek olay (eskiyen maliyet önerisi) yalnız bildirim üretir; mali sonucu yoktur, mali kanıt aranmaz.
İzin, gerekçe, geçmiş ve tekrar koruması tek testte: `a_retry_needs_the_permission…`.

**Sınır:** kurtarılan olayın etkisi, kendisinden sonraki olaylardan sonra oluşur. Sıraya duyarlı tüketici bunu reddedebilmelidir
(`OutboxPermanentFailureException`).

`AddWorkOutboxRequeue`: boş iki sütun ve bir kontrol. Down, konum veya bekleyen istek varken **THROW 52640** ile reddeder (forward fix).
Migration hiçbir kalıcı veritabanına uygulanmadı.

## Ortak dosyalarda kalan (sahibi yazar)

- `work.outbox.requeue` kayıtlıdır (`ErpPermissions`, Work izin bildirimi 5), kimseye verilmedi; uçlar `Program.cs`'te bağlı.
- OpenAPI, KAPSAM, recovery ve mimari pinleri; `tools/relational_inventory/work.txt` (`Recovery_…` 11 test), `manufacturing.txt` (`A_requeued_event_that_was_already_posted…`), `accounting.txt` (`A_requeued_sales_invoice_event…`, `A_requeued_finance_event…`, `Three_finance_events_wait…`).

K3'tür: migration ve yeni izin içerir, iki bağımsız inceleme ister.
