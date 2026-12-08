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
3. **Eksik ölçüyü sekmenin altındaki boş satırlara ekleyin.** Aile, kesit türü ve ölçüleri doldurun. Kontrol sütunu sistemin kurallarını ve kararları uygular (kırmızı = sistem reddeder veya kararlara aykırı):
   - kesit türüne göre zorunlu ölçüler,
   - sıfırdan büyük ve en çok 3 ondalık,
   - 2×et ≤ çap/kenar,
   - köşebentte kalınlık < en, farklı kollu köşebentte ayrıca kalınlık < yükseklik, lamada kalınlık ≤ en, hasırda tel < göz aralığı,
   - kesit türünde olmayan ölçü boş kalır (ör. sacta çap, boruda kalınlık, rulo/bantta boy),
   - profil serisi yalnız UPN/NPI/IPE/HEA/HEB/HEM; profil ölçüsü en çok 16 karakter, yalnız büyük harf, rakam ve nokta,
   - boyalı ERW'de yüzey en çok 200 karakter; inşaat demirinde kaplama boş (KIM-D69),
   - kalite ve satış birimi listeden,
   - mükerrer kart.
4. **İki anlamlı iki kolon:**
   - **Boy mm:** sac, hasır, köşebent, lama, kare, hadde profili ve inşaat demirinde ölçü satırının boyudur (`LengthMm`). Boru ve kutu profilde standart boy kart alanıdır (KIM-D70); bu kesitlerde ölçü satırında boy yoktur.
   - **Kaplama sınıfı / renk:** boyalı ERW boru ve kutu profilde sistemin yüzey alanıdır (`SurfaceFinish`, zorunlu). Diğer kesitlerde kaplama sınıfı kart özelliğidir; ölçü satırına yazılmaz.
5. **Su/doğalgaz borusu (EN 10255):** Bu aile KIM-D69'un 19 ailesinde yoktur. 31 ölçü standart kartlara girer: KIM-D69'a ek, Sinan 6 Aralık 2026 cevabı; karar kaydı bekliyor.
6. **Satış birimi:** "Varsayılan satış birimi" kg olarak gelir; adetle sattığınız üründe "adet" seçin (KIM-D94).
7. **GTİP ve Mikro stok kodu:** Biliniyorsa yazın. Bir Mikro kodu birden çok satırda olabilir (KIM-D90). Bugünkü stok açılış biçimi ürünü yalnız Mikro koduyla bulur; birden çok karta düşen kodların sayımı ERP ürün kodu kolonu eklenince yüklenir.
8. **kg/m sütunu bilgi amaçlıdır** ve karta elle girilmez. Değerler aday; ana veri yetkilisi onaylar. Hasırda Q tiplerinin kg/levha değeri TS 4559 yöntemiyle hesaplanmış aday değerdir (kg/m kaynağı sütununda); R tipleri doğrulanana kadar boştur. Onaylanana kadar kg↔adet dönüşümü bloklu kalır (KIM-D96/D107).
9. **Kod yazmayın.** Ürün kodunu sistem verir (SAC-1, BRP-1 …).
10. **İşaretlediğiniz dosyayı geri gönderin.** Satır satır kontrol raporu çıkarırım. İlk içe aktarma, ürün grupları ve aileler sisteme eklendikten sonra yapılır.
