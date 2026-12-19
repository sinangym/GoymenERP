# O-8 — 21–22 Aralık sentetik prova-1 hazırlığı (yürütme onayınızı bekler)

| Başlık | Öneri |
|---|---|
| Ortam | YOL-D90'a göre ayrı test ortamı (sanal sunucu, VPN arkası). Kurulu olup olmadığı bu oturumdan doğrulanamadı. Kurulu değilse prova bu ortamda yapılamaz; kurulum ayrı insan kapısıdır. |
| Sürüm | Prova anındaki main SHA'sı (bugün `ca8e2c6c`). tren-13 main'e girmediyse prova onun içeriğini kapsamaz; bu rapora yazılır. |
| Kapsam | Yükleme (cari, ürün, stok sayımı, açık kalemler, çek/senet, limit), onay akışları, kontrol, yedekten geri yükleme (YOL-D94: teknik prova). |
| Veri güvenliği | Yalnız depodaki SENTETIK_*.xlsx dosyaları. Gerçek şirket verisi yok. Gizli bilgi depoya veya AI oturumuna yazılmaz. |
| Veritabanı etkisi | Yalnız test veritabanı. Migration'lar test veritabanına uygulanır (bu ayrı onay maddesidir). Canlı veritabanı yoktur, dokunulmaz. |
| Geri dönüş | Prova öncesi test veritabanının yedeği; prova sonunda geri yükleme denemesi kanıtın parçasıdır. Başarısızlıkta veritabanı yedekten geri yüklenir. |
| Başarı ölçütü | Her yükleme dosyası hata raporuyla tamamlanır; kayıt sayıları ve toplamlar kaynak toplamlarıyla eşleşir; hatalı test dosyası (SENTETIK_..._HATALI) reddedilir; en az bir onay akışı uçtan uca geçer; geri yükleme sonrası sayılar aynıdır; süreler ölçülür. Çalışmayan veya kısmen çalışan adım başarısız sayılır. |
| Maliyet | Ek ücretli kaynak yok. İnsan süresi: yükleme yapan kişi ve onaylayan kişi (yaklaşık yarım gün, tahmin). |
| Çıktı | Prova-1 raporu: adımlar, süreler, bulgular, kanıtlar. AG-001 kartı buna göre güncellenir. |

**Önkoşullar (sizden):** test ortamının var olduğunun teyidi; provayı yürütecek kişi; migration'ların test veritabanına uygulanma onayı.
