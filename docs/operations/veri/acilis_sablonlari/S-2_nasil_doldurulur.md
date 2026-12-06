# S-2 Ürün kartı hazırlık listesi — nasıl doldurulur (kısa not)

Dosya: `S-2_urun_karti_hazirlik_GDC_v1.xlsx`. Standart ürün kartları bu listede hazırlanır. Özel ölçüleri sonra yetkili rol kartta tek tek açar.

1. **Sekmeler kod gruplarına göre ayrılır:**
   - SAC: 1085 satır
   - BRP: 720
   - HAD: 496
   - INS: 21
   - HRD: 4
   - HZM: 6
2. **Her satır bir karttır.** "Tut?" = E açılır, H açılmaz. Satırlar "E" olarak gelir; tutmadığınız ölçüyü H yapın. H yapılan satır gri görünür ve kontrol edilmez.
3. **Eksik ölçüyü sekmenin altındaki boş satırlara ekleyin.** Aile, kesit türü ve ölçüleri doldurun. Kontrol sütunu sistemin kurallarını uygular:
   - kesit türüne göre zorunlu ölçüler,
   - sıfırdan büyük ve en çok 3 ondalık,
   - 2×et ≤ çap/kenar,
   - köşebentte kalınlık < en, lamada kalınlık ≤ en, hasırda tel < göz aralığı,
   - rulo/bant kartında boy olmaz,
   - kalite ve satış birimi listeden,
   - mükerrer kart.
4. **Satış birimi:** "Varsayılan satış birimi" kg olarak gelir; adetle sattığınız üründe "adet" seçin (KIM-D94).
5. **GTİP ve Mikro stok kodu:** Biliniyorsa yazın. Bir Mikro kodu birden çok satırda olabilir (KIM-D90).
6. **kg/m sütunu bilgi amaçlıdır** ve karta elle girilmez. Değerler aday; ana veri yetkilisi onaylar. Hasırın kg değeri TS 4559 tablosu gelene kadar boş kalır (KIM-D107).
7. **Kod yazmayın.** Ürün kodunu sistem verir (SAC-1, BRP-1 …).
8. **İşaretlediğiniz dosyayı geri gönderin.** Satır satır kontrol raporu çıkarırım. İlk içe aktarma, ürün grupları ve aileler sisteme eklendikten sonra yapılır.
