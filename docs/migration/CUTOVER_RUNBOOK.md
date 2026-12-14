# Big-Bang Cutover Runbook

1. Son tam prova sonuçlarını ve rollback süresini onayla.
2. Yeni kayıt giriş saatini ve bakım penceresini ilan et.
3. Eski sistemleri yazmaya kapat; tam DB/dosya yedeği al.
4. Final delta çıkar, checksum ve batch manifest üret.
5. Yeni ERP’ye yükle; sayı, kg, adet, tutar, açık işlem ve belge hash mutabakatı yap.
   - Prova ve canlı açılışta finans açılış dosyalarının yükleme sırası: önce çek/senet (`Cek_Senet`), sonra açık
     alacak (`Acik_Alacak`). Ters sırada `KarsiliksizEvrak` satırı evraka bağlanmaz, evrak tam riskte kalır ve
     mutabakatta uyarı olarak görünür (SINAN-CEVAP 7657376509 md.3; ayrıntı:
     `docs/operations/veri/acilis_sablonlari/README.md`).
   - Açılış mutabakat raporu provada `tools/migration/reconcile_opening_totals.py ... --exceptions` ile çıkarılır
     (SINAN-CEVAP 7657376509 md.2).
6. CompanyId, yetki, sipariş, stok, tahsis, üretim, finans ve belge smoke testlerini çalıştır.
7. Production’ı aç; ilk işlemleri audit/korelasyonla izle.
8. Kritik fark varsa rollback kararını önceden belirlenmiş zaman sınırında uygula.
9. Başarı halinde eski uygulamayı salt okunur/arşiv durumuna al.
10. Cutover raporu ve nihai SoT tarihini kaydet.
