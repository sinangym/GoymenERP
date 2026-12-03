# Göymen ERP üretim şema paketi — kurulum

Bu klasör tek bir kaynak commit'inden üretildi (`manifest.json` → `sourceCommit`). İçindeki SQL dosyaları
**yalnız inceleme kopyasıdır**; doğrudan uygulanmaz. Bazı migration'lar aynı adımda ekledikleri kolonu hemen
kullandığı için düz SQL betiği SQL Server'da derlenemez. Şema, aynı commit'ten yayımlanan uygulamanın açık
operatör komutuyla kurulur.

## İnsan kapısı

Hedef veritabanını seçmek, uygulamayı yayımlamak ve komutu çalıştırmak deployment kararıdır (Sinan/BT).
Komut hiçbir şirket, kullanıcı, rol, yetki veya politika kaydı yazmaz.

## Adımlar

1. `SHA256SUMS` dosyasını doğrulayın (Linux: `sha256sum --check SHA256SUMS`; Windows: her dosya için
   `Get-FileHash -Algorithm SHA256`). Kaynak deposunda `python3 tools/generate_production_migration_package.py --check <klasör>`
   aynı denetimi yapar.
2. DBA/BT `NN-<Context>.sql` inceleme kopyalarını ve `manifest.json` içindeki migration listesini inceler.
3. Hedef veritabanı boş olarak oluşturulur ve **RCSI açılır** (`SQL_SERVER_RCSI_READINESS_RUNBOOK.md`).
4. **Tam yedek alınır** (yeni kurulumda bile; geri dönüş noktası).
5. Aynı `sourceCommit`'ten yayımlanan API, hedef bağlantı dizesiyle (gizli kasadan `DB_CONNECTION_STRING`) şu komutla
   çalıştırılır; web sunucusu başlamaz:

   ```
   dotnet GoymenERP.Api.dll database migrate --backup-confirmed
   ```

   Komut bağlamları `ORDER` dosyasındaki sırayla uygular, her bağlam için uygulanan migration sayısını yazar.
   RCSI kapalıysa hiçbir şey uygulamadan durur. Ürün çalışma zamanı kapalıysa Ürün bağlamları atlanır.
   Çıkış kodu: 0 tamamlandı, 1 reddedildi/başarısız, 2 kullanım hatası. Başarısız migration geri alınır; önceki
   bağlamlar uygulanmış kalır (ileri düzeltme).
6. Komut ikinci kez çalıştırıldığında "toplam 0 migration" yazmalıdır.
7. API normal başlatılır; `GET /health/ready` = 200 şema uyumluluğunu gösterir. Bu, işletme kabulü değildir.

8. İlk şirketler ve Sistem Yöneticisi rol tanımı onaylı dosyadan yüklenir (önce denetim, sonra `--apply`):

   ```
   dotnet GoymenERP.Api.dll setup initial-reference --file <onaylı.json>
   dotnet GoymenERP.Api.dll setup initial-reference --file <onaylı.json> --apply
   ```

   Komut kimseye rol atamaz. Ardından ilk kişi `dotnet GoymenERP.Api.dll identity bootstrap-founder` ile oluşturulur.

Ayrıntılar (şirket açma, rol atama) `CANLI_ORTAM_KURULUM_REHBERI_v1.md` 4.5–4.6'dadır.
