# O-8 — Prova-1 için eksik kanıtlar ve yeniden doğrulama listesi

## Eksik kanıtlar (hepsi doğrulanmadı)
| Kanıt | Durum |
|---|---|
| İzole test ortamının varlığı (YOL-D90: ayrı sanal sunucu, VPN arkası) | Kanıt yok |
| Sorumlu kişi (provayı yürüten) | Belirlenmedi |
| Bağımsız onaylayan (yürütenden farklı) | Belirlenmedi |
| Hedef sürüm (tam SHA) | Seçilmedi; aşağıya bakın |
| Veritabanı ayrımı (test DB'si canlı/başka veriden ayrı) | Kanıt yok |
| Yedek ve geri dönüş yöntemi (prova öncesi yedek + geri yükleme denemesi) | Kanıt yok |
| İki ayrı onay: (1) prova yürütme, (2) test veritabanına migration uygulama | Bekliyor |

## Hedef sürüm seçimi
- main `ca8e2c6c` son yeşil CI 15 Aralık.
- Kesim adayı tren-13 `507943f124`: main'i tamamen içerir, main'den 149 commit önde, 123 dosya farklı (+14 674 / −917). Bu head'de hiç CI koşmadı; pin'ler kayık.
- Prova-1 yalnız fiilen sınanan sürümü kapsar. main ile yapılırsa tren-13 içeriği prova kapsamına girmez.

## main ↔ kesim adayı farkı için yeniden doğrulama listesi
| Alan | Fark | Prova sonrası yeniden doğrulanacak |
|---|---|---|
| Ön yüz | 39 dosya | Finans ekranları, masraf ödemesi, yükleme ekranları |
| Finance modülü | 18 dosya | Masraf ödemesi ve ret karşı kaydı, açılış partileri |
| Api | 10 dosya | Uç noktalar, AI yetki daraltması (#1465) |
| Accounting | 2 dosya | Fiş kaynakları |
| Migration | 3 dosya | Test DB'sine uygulama ve geri alma (THROW forward-fix) |
| Sözleşmeler | OpenAPI, AI release-knowledge | Pin yeniden üretimi |
| Testler | 34 dosya | Tam CI (tren head'inde bir kez) |
| Kararlar | 6 dosya | Sicil eşliği doğrulayıcısı |
