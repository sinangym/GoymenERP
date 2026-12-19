---
kimlik: RK-MUHASEBE-MIKRO-AKTARIM
baslik: Mikro aktarımı: aktarım satırı, parti ve Mikro fiş no geri yazımı
durum: uygulanmadi
yetki: accounting.mikro-export.read
kanit: src/backend/GoymenERP.Api/Endpoints/AccountingEndpoints.MikroExport.cs | /api/v1/accounting/mikro-export
---
Onaylı her muhasebe fişi için bir aktarım satırı tutulur. Satır Hazır, Dosyada (aktarım partisine girdi), Mikro'da
(Mikro fiş numarası yazıldı) veya Reddedildi (gerekçeli) durumundadır. Kaynak türünün kayıt sahibi tanımsızsa, Mikro'da
tutuluyorsa, hesabın Mikro planında kodu yoksa ya da Cari'nin Mikro kodu boşsa satır gerekçesiyle kuyruğa düşer.

Aynı Mikro fiş numarası şirkette ikinci bir fişe yazılamaz; yanlış numara gerekçeyle düzeltilir ve denetim kaydında
kalır. Ters fiş ve düzeltme fişi kendi satırıyla gider, asıl satır silinmez. Dosya biçimi sonraki dilimdedir; ekran ve
yetki ataması henüz yoktur, bu yüzden not pakete girmez.
